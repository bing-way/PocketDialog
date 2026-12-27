package main

import (
	"crypto/rand"
	"crypto/sha256"
	"encoding/base64"
	"encoding/hex"
	"errors"
	"io"
	"math/big"
	"net"
	"os"
	"path/filepath"
	"sync"
	"time"

	qr "github.com/skip2/go-qrcode"
)

// The desktop is the only writer of these commands. These fields never come from HTTP.
type command struct {
	Action, Mode, Bind, Dir, Path string
	Turn                          int
}

type state struct {
	Phase, Mode, Code, Name, Message string
	Size, Bytes                      int64
	Turn, Seconds                    int
}

// LocalPath, URL, QR and Digest are sent to the desktop pipe only.
type event struct {
	state
	LocalPath, Digest, URL, QR string
}

type bridge struct {
	sync.Mutex
	host, client string
	key          [32]byte
	subnet       *net.IPNet
	expires      time.Time
	s            state
	source       *os.File
	info         os.FileInfo
	dir          string
	send         func(event)
	stopped      bool
	transfers    sync.WaitGroup
}

func randomToken() string {
	var b [24]byte
	if _, err := rand.Read(b[:]); err != nil {
		panic("entropy unavailable")
	}
	return base64.RawURLEncoding.EncodeToString(b[:])
}

func pairingCode() string {
	x, err := rand.Int(rand.Reader, big.NewInt(900000))
	if err != nil {
		panic("entropy unavailable")
	}
	return x.Add(x, big.NewInt(100000)).String()
}

func (b *bridge) snapshot() state {
	snap := b.s
	snap.Seconds = max(0, int(time.Until(b.expires).Seconds()))
	return snap
}

func (b *bridge) notice() {
	if !b.stopped {
		b.send(event{state: b.snapshot()})
	}
}

func (b *bridge) begin(c command) error {
	b.Lock()
	defer b.Unlock()
	if b.stopped || (b.s.Phase != "" && b.s.Phase != "done" && b.s.Phase != "failed") {
		return errors.New("请先结束当前传输。")
	}
	next := state{Phase: "waiting", Mode: c.Mode, Code: b.s.Code, Turn: b.s.Turn + 1}
	if b.client != "" {
		if c.Mode == "receive" {
			next.Phase = "paired"
		} else {
			next.Phase = "request"
		}
	}
	switch c.Mode {
	case "receive":
		if !filepath.IsAbs(c.Dir) {
			return errors.New("收件目录无效。")
		}
		di, err := os.Lstat(c.Dir)
		if err != nil || !di.IsDir() || di.Mode()&os.ModeSymlink != 0 {
			return errors.New("收件目录不可用。")
		}
		b.dir = c.Dir
	case "send":
		f, st, err := openSource(c.Path)
		if err != nil {
			return err
		}
		b.source, b.info = f, st
		next.Name, next.Size = filepath.Base(c.Path), st.Size()
	default:
		return errors.New("不支持的传输方向。")
	}
	b.s = next
	if next.Turn == 1 {
		url := "http://" + b.host + "/#" + b.secret()
		png, err := qr.Encode(url, qr.Medium, 352)
		if err != nil {
			return errors.New("生成二维码失败。")
		}
		b.send(event{state: b.snapshot(), URL: url, QR: base64.StdEncoding.EncodeToString(png)})
	} else {
		b.notice()
	}
	return nil
}

func (b *bridge) allow(n int) {
	b.Lock()
	defer b.Unlock()
	if b.stopped || n != b.s.Turn || b.client == "" || time.Now().After(b.expires) {
		return
	}
	switch b.s.Phase {
	case "offered":
		b.s.Phase = "ready"
	case "request":
		b.s.Phase = "available"
	default:
		return
	}
	b.notice()
}

func (b *bridge) finish(path, digest string, err error) {
	b.Lock()
	defer b.Unlock()
	if b.source != nil {
		b.source.Close()
		b.source = nil
	}
	if b.stopped {
		return
	}
	if err != nil {
		b.s.Phase = "failed"
		b.s.Message = err.Error()
		b.notice()
		return
	}
	b.s.Phase = "done"
	if b.s.Mode == "send" {
		b.s.Phase = "delivered"
	}
	b.s.Bytes = b.s.Size
	b.send(event{state: b.snapshot(), LocalPath: path, Digest: digest})
}

func (b *bridge) isStopped() bool {
	b.Lock()
	defer b.Unlock()
	return b.stopped || time.Now().After(b.expires)
}

func (b *bridge) progress(n int64) {
	b.Lock()
	defer b.Unlock()
	if b.stopped {
		return
	}
	b.s.Bytes = n
	b.notice()
}

func (b *bridge) close() {
	b.Lock()
	b.stopped = true
	b.Unlock()
	b.transfers.Wait()
	if b.source != nil {
		b.source.Close()
		b.source = nil
	}
}

func copyExact(dst io.Writer, src io.Reader, total int64, progress func(int64)) (string, error) {
	h := sha256.New()
	w := io.MultiWriter(dst, h)
	buf := make([]byte, blockSize)
	var sent int64
	last := time.Now()
	for sent < total {
		n, err := io.ReadFull(src, buf[:min(int64(len(buf)), total-sent)])
		if err != nil {
			return "", err
		}
		if _, err = w.Write(buf[:n]); err != nil {
			return "", err
		}
		sent += int64(n)
		if time.Since(last) > 150*time.Millisecond {
			progress(sent)
			last = time.Now()
		}
	}
	return hex.EncodeToString(h.Sum(nil)), nil
}
