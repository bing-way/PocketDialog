package main

import (
	"bufio"
	"bytes"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"
)

func fixture(t *testing.T, mode, path string) (*bridge, string, *[]event) {
	t.Helper()
	mask, err := localInterface("127.0.0.1")
	if err != nil {
		t.Fatal(err)
	}
	events := []event{}
	b := &bridge{key: newKey(), host: "127.0.0.1:36661", subnet: mask, expires: time.Now().Add(time.Minute), send: func(e event) { events = append(events, e) }}
	if err = b.begin(command{Mode: mode, Path: path, Dir: t.TempDir()}); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(b.close)
	return b, randomToken(), &events
}

func request(b *bridge, id, route string, turn int, body []byte) *http.Request {
	method := "POST"
	if route == "state" {
		method = "GET"
	}
	if route == "offer" {
		body = seal(&b.key, frameOffer, turn, 0, body)
	}
	if route == "upload" {
		var wire bytes.Buffer
		w := &frameWriter{raw: &wire, key: &b.key, kind: frameIncoming, turn: turn}
		copyExact(w, bytes.NewReader(body), int64(len(body)), func(int64) {})
		body = wire.Bytes()
	}
	r := httptest.NewRequest(method, "http://"+b.host+"/"+route, bytes.NewReader(body))
	r.RemoteAddr = "127.0.0.1:30000"
	proof := seal(&b.key, frameRequest, turn, 0, []byte(id+"\n"+method+" /"+route))
	r.Header.Set("X-Pocket-Proof", base64.RawURLEncoding.EncodeToString(proof))
	r.Header.Set("X-Pocket-Turn", fmt.Sprint(turn))
	return r
}
func do(b *bridge, r *http.Request) *httptest.ResponseRecorder {
	w := httptest.NewRecorder()
	b.ServeHTTP(w, r)
	return w
}
func call(t *testing.T, b *bridge, id, op string, turn, expect int, payload []byte) []byte {
	t.Helper()
	w := do(b, request(b, id, op, turn, payload))
	if w.Code != expect {
		t.Fatalf("%s got %d expected %d: %s", op, w.Code, expect, w.Body)
	}
	if w.Code == 200 && op != "download" {
		plain, ok := unseal(&b.key, frameState, 0, 0, w.Body.Bytes())
		if !ok {
			t.Fatal("invalid state envelope")
		}
		return plain
	}
	return w.Body.Bytes()
}
func offer(name string, n int) []byte {
	p, _ := json.Marshal(map[string]any{"Name": name, "Size": n})
	return p
}

func TestAccess(t *testing.T) {
	b, id, _ := fixture(t, "receive", "")
	for _, mod := range []func(*http.Request){
		func(r *http.Request) { r.Header.Del("X-Pocket-Proof") },
		func(r *http.Request) { r.Host = "localhost" },
		func(r *http.Request) { r.Header.Set("Origin", "https://invalid.example") },
		func(r *http.Request) { r.RemoteAddr = "10.1.1.1:50" },
	} {
		r := request(b, id, "join", 1, nil)
		mod(r)
		if w := do(b, r); w.Code != 403 {
			t.Fatalf("unverified client: %d", w.Code)
		}
	}
	if b.client != "" {
		t.Fatal("invalid join changed owner")
	}
	call(t, b, id, "join", 1, 200, nil)
	if len(b.s.Code) != 6 {
		t.Fatal("comparison code missing")
	}
	call(t, b, randomToken(), "join", 1, 403, nil)
	call(t, b, randomToken(), "state", 1, 403, nil)
	b.expires = time.Now().Add(-time.Second)
	call(t, b, id, "state", 1, 410, nil)
	b.allow(1)
	if b.s.Phase != "paired" {
		t.Fatal("approval after deadline")
	}
}
func TestLocalBindings(t *testing.T) {
	for _, ip := range []string{"", "localhost", "::", "::1", "0.0.0.0", "127.0.0.2", "1.2.3.4", "169.254.1.7"} {
		if _, err := localInterface(ip); err == nil {
			t.Fatal(ip)
		}
	}
	m, err := localInterface("127.0.0.1")
	if err != nil || m.Contains(net.ParseIP("127.0.0.2")) {
		t.Fatal("loopback bind")
	}
}
func TestReceiveApprovalAndTurns(t *testing.T) {
	b, id, events := fixture(t, "receive", "")
	data := []byte("用真实字节检查上传\n")
	call(t, b, id, "join", 1, 200, nil)
	call(t, b, id, "upload", 1, 409, data)
	for _, s := range []string{"../file.txt", "X:\\doc.pdf", "CON.txt", "AUX.txt", "COM¹.txt", "doc\u202E.txt", "a:b.pdf", "a\000b.txt", "文稿.exe", "readme.html", "file.lnk", "a.txt.", "..", "a.txt/", "desktop.ini"} {
		call(t, b, id, "offer", 1, 400, offer(s, 4))
	}
	call(t, b, id, "offer", 1, 400, offer("材料.pdf", 0))
	call(t, b, id, "offer", 1, 400, offer("材料.pdf", int(maxBytes+1)))
	call(t, b, id, "offer", 1, 200, offer("新 材料.txt", len(data)))
	call(t, b, id, "upload", 1, 409, data)
	b.allow(999)
	call(t, b, id, "upload", 1, 409, data)
	entries, _ := os.ReadDir(b.dir)
	if len(entries) != 0 {
		t.Fatal("file on disk before consent")
	}
	b.allow(1)
	call(t, b, id, "upload", 1, 400, []byte("x"))
	result := call(t, b, id, "upload", 1, 200, data)
	if bytes.Contains(result, []byte("LocalPath")) || bytes.Contains(result, []byte(b.secret())) {
		t.Fatal("private desktop data in response")
	}
	last := (*events)[len(*events)-1]
	actual, err := os.ReadFile(last.LocalPath)
	sum := sha256.Sum256(data)
	if err != nil || !bytes.Equal(actual, data) || last.Digest != hex.EncodeToString(sum[:]) {
		t.Fatal("byte comparison failed")
	}
	call(t, b, id, "upload", 1, 409, data)
	if err := b.begin(command{Mode: "receive", Dir: b.dir}); err != nil {
		t.Fatal(err)
	}
	call(t, b, id, "offer", 1, 409, offer("another.txt", 1))
	call(t, b, id, "offer", 2, 200, offer("新 材料.txt", 1))
	b.allow(2)
	call(t, b, id, "upload", 2, 200, []byte("a"))
	other := (*events)[len(*events)-1]
	if last.LocalPath == other.LocalPath {
		t.Fatal("name collision")
	}
	if got, _ := os.ReadFile(last.LocalPath); !bytes.Equal(got, data) {
		t.Fatal("overwrote old file")
	}
}

func TestSingleDownload(t *testing.T) {
	file := filepath.Join(t.TempDir(), "机密示例.txt")
	payload := bytes.Repeat([]byte("test"), 200003)
	if err := os.WriteFile(file, payload, 0600); err != nil {
		t.Fatal(err)
	}
	b, id, _ := fixture(t, "send", file)
	for _, op := range []string{"join", "state"} {
		r := call(t, b, id, op, 1, 200, nil)
		if bytes.Contains(r, []byte("机密")) || bytes.Contains(r, []byte(fmt.Sprint(len(payload)))) {
			t.Fatal("metadata sent before approval")
		}
	}
	call(t, b, id, "download", 1, 409, nil)
	b.allow(1)
	var wg sync.WaitGroup
	var success atomic.Int32
	for i := 0; i < 12; i++ {
		wg.Add(1)
		go func() {
			defer wg.Done()
			w := do(b, request(b, id, "download", 1, nil))
			if w.Code == 200 {
				if bytes.Contains(w.Body.Bytes(), payload[:100]) {
					t.Error("unexpected cleartext")
				}
				read := &frameReader{raw: w.Body, key: &b.key, kind: frameOutgoing, turn: 1, remaining: int64(len(payload))}
				result, err := io.ReadAll(read)
				if err == nil && bytes.Equal(result, payload) {
					success.Add(1)
				} else {
					t.Error("incorrect result")
				}
			} else if w.Code != 409 {
				t.Error("unexpected download response")
			}
		}()
	}
	wg.Wait()
	if success.Load() != 1 {
		t.Fatal("repeat grant")
	}
}
func TestCancelledAndIncomplete(t *testing.T) {
	for _, mode := range []string{"cancel", "invalid", "short"} {
		t.Run(mode, func(t *testing.T) {
			dir := t.TempDir()
			data := []byte("%PDF-1.4\n" + strings.Repeat("x", 1024))
			size := len(data)
			if mode == "invalid" {
				data[0] = 'x'
			}
			if mode == "short" {
				size++
			}
			_, _, err := receiveFile(dir, "file.pdf", int64(size), bytes.NewReader(data), func(int64) {}, func() bool { return mode == "cancel" })
			if err == nil {
				t.Fatal("incomplete transfer accepted")
			}
			entries, _ := os.ReadDir(dir)
			if len(entries) != 0 {
				t.Fatal("leftover partial output")
			}
		})
	}
}
func TestOwnerLifecycle(t *testing.T) {
	for _, variant := range []string{"stop", "eof", "expire"} {
		t.Run(variant, func(t *testing.T) {
			input, tx := io.Pipe()
			rx, output := io.Pipe()
			defer tx.Close()
			defer rx.Close()
			ended := make(chan error, 1)
			go func() { ended <- run(input, output, 400*time.Millisecond); output.Close() }()
			enc := json.NewEncoder(tx)
			enc.Encode(command{Action: "start", Bind: "127.0.0.1", Mode: "receive", Dir: t.TempDir()})
			sc := bufio.NewScanner(rx)
			var start event
			if !sc.Scan() || json.Unmarshal(sc.Bytes(), &start) != nil || start.URL == "" {
				t.Fatal("no local session")
			}
			uri := strings.Split(start.URL, "#")[0]
			c := http.Client{Timeout: 2 * time.Second, Transport: &http.Transport{DisableKeepAlives: true}}
			res, err := c.Get(uri)
			if err != nil {
				t.Fatal(err)
			}
			io.Copy(io.Discard, res.Body)
			res.Body.Close()
			if variant == "stop" {
				enc.Encode(command{Action: "stop"})
			} else if variant == "eof" {
				tx.Close()
			} else {
				if !sc.Scan() || !strings.Contains(sc.Text(), "expired") {
					t.Fatal("timeout event missing")
				}
			}
			select {
			case err := <-ended:
				if err != nil {
					t.Fatal(err)
				}
			case <-time.After(2 * time.Second):
				t.Fatal("did not stop")
			}
			if r, err := c.Get(uri); err == nil {
				r.Body.Close()
				t.Fatal("listener survived owner")
			}
		})
	}
}
