package main

import (
	_ "embed"
	"encoding/base64"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"strconv"
	"strings"
	"time"
)

//go:embed phone.html
var phonePage []byte

//go:embed phone.js
var phoneJS []byte

//go:embed phone.css
var phoneCSS []byte

//go:embed stack.js
var stackJS []byte

//go:embed third_party/tweetnacl/nacl-fast.min.js
var naclJS []byte

//go:embed channel.js
var channelJS []byte

func problem(w http.ResponseWriter, status int, s string) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	json.NewEncoder(w).Encode(map[string]string{"Error": s})
}

func (b *bridge) reply(w http.ResponseWriter) {
	s := b.snapshot()
	if s.Mode == "send" && (s.Phase == "request" || s.Phase == "waiting") {
		s.Name = ""
		s.Size = 0
	}
	payload, _ := json.Marshal(s)
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Write(seal(&b.key, frameState, 0, 0, payload))
}

func (b *bridge) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	h := w.Header()
	h.Set("Cache-Control", "no-store")
	h.Set("Referrer-Policy", "no-referrer")
	h.Set("X-Content-Type-Options", "nosniff")
	h.Set("X-Frame-Options", "DENY")
	h.Set("Content-Security-Policy", "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")
	h.Set("Cross-Origin-Resource-Policy", "same-origin")
	addr, _, err := net.SplitHostPort(r.RemoteAddr)
	origin := r.Header.Get("Origin")
	if err != nil || !b.subnet.Contains(net.ParseIP(addr)) || r.Host != b.host || (origin != "" && origin != "http://"+b.host) {
		problem(w, 403, "请使用本次二维码，并连接相同局域网。")
		return
	}
	if r.Method == "GET" {
		switch r.URL.Path {
		case "/":
			h.Set("Content-Type", "text/html; charset=utf-8")
			w.Write(phonePage)
			return
		case "/phone.css":
			h.Set("Content-Type", "text/css; charset=utf-8")
			w.Write(phoneCSS)
			return
		case "/phone.js":
			h.Set("Content-Type", "text/javascript; charset=utf-8")
			w.Write(phoneJS)
			return
		case "/nacl.js":
			h.Set("Content-Type", "text/javascript; charset=utf-8")
			w.Write(naclJS)
			return
		case "/channel.js":
			h.Set("Content-Type", "text/javascript; charset=utf-8")
			w.Write(channelJS)
			return
		case "/stack.js":
			h.Set("Content-Type", "text/javascript; charset=utf-8")
			w.Write(stackJS)
			return
		}
	}
	op := r.Method + " " + r.URL.Path
	token := r.Header.Get("X-Pocket-Proof")
	turn, parseErr := strconv.Atoi(r.Header.Get("X-Pocket-Turn"))
	if parseErr != nil || turn < 0 || turn > 1000000 || len(token) > 256 {
		problem(w, 403, "请重新扫描电脑上的二维码。")
		return
	}
	proof, err := base64.RawURLEncoding.Strict().DecodeString(token)
	plain, ok := unseal(&b.key, frameRequest, turn, 0, proof)
	id, action, cut := strings.Cut(string(plain), "\n")
	client, decodeErr := base64.RawURLEncoding.Strict().DecodeString(id)
	if err != nil || !ok || !cut || action != op || len(id) != 32 || len(client) != 24 || decodeErr != nil {
		problem(w, 403, "请重新扫描电脑上的二维码。")
		return
	}
	// Never hold the state lock while reading a body from a potentially slow browser.
	var offer struct {
		Name string
		Size int64
	}
	if op == "POST /offer" {
		box, err := io.ReadAll(io.LimitReader(r.Body, 2049))
		data, valid := unseal(&b.key, frameOffer, turn, 0, box)
		if err != nil || !valid || len(box) > 2048 || json.Unmarshal(data, &offer) != nil {
			problem(w, 400, "文件信息无效。")
			return
		}
	}
	b.Lock()
	defer b.Unlock()
	if b.stopped || time.Now().After(b.expires) {
		problem(w, 410, "连接已结束。")
		return
	}
	if op == "POST /join" && b.client == "" {
		b.client = id
		b.s.Code = pairingCode()
		if b.s.Mode == "receive" {
			b.s.Phase = "paired"
		} else {
			b.s.Phase = "request"
		}
		b.notice()
	}
	if id != b.client {
		problem(w, 403, "该二维码已被另一页使用。请在电脑上断开后重试。")
		return
	}
	if op == "GET /state" || op == "POST /join" {
		b.reply(w)
		return
	}
	if r.Header.Get("X-Pocket-Turn") != strconv.Itoa(b.s.Turn) {
		problem(w, 409, "电脑已切换任务，请刷新页面。")
		return
	}
	switch op {
	case "POST /offer":
		if b.s.Phase != "paired" {
			break
		}
		if offer.Size <= 0 || offer.Size > maxBytes || !safeLeaf(offer.Name) || !incomingType(offer.Name) {
			problem(w, 400, "请选择不超过 128 MiB 的照片、视频、PDF 或 TXT，文件名请简短。")
			return
		}
		b.s.Phase = "offered"
		b.s.Name = offer.Name
		b.s.Size = offer.Size
		b.notice()
		b.reply(w)
		return
	case "POST /upload":
		if b.s.Phase != "ready" {
			break
		}
		if r.ContentLength != wireSize(b.s.Size) || len(r.TransferEncoding) > 0 {
			problem(w, 400, "文件大小已变化。")
			return
		}
		b.s.Phase = "uploading"
		b.notice()
		dir, name, size := b.dir, b.s.Name, b.s.Size
		b.transfers.Add(1)
		b.Unlock()
		clientFile := &frameReader{raw: r.Body, key: &b.key, remaining: size, turn: turn, kind: frameIncoming}
		path, digest, err := receiveFile(dir, name, size, clientFile, b.progress, b.isStopped)
		b.finish(path, digest, err)
		b.transfers.Done()
		b.Lock()
		if err != nil {
			problem(w, 422, err.Error())
			return
		}
		b.reply(w)
		return
	case "POST /receipt":
		if b.s.Mode != "send" || b.s.Phase != "delivered" {
			break
		}
		b.s.Phase = "done"
		b.notice()
		b.reply(w)
		return
	case "POST /download":
		if b.s.Phase != "available" || b.source == nil {
			break
		}
		st, err := b.source.Stat()
		if err != nil || st.Size() != b.info.Size() || !st.ModTime().Equal(b.info.ModTime()) {
			b.s.Phase = "failed"
			b.s.Message = "文件有变化，请在电脑上重新选择。"
			b.source.Close()
			b.source = nil
			b.notice()
			problem(w, 409, b.s.Message)
			return
		}
		reader, size := b.source, b.s.Size
		b.s.Phase = "downloading"
		b.notice()
		h.Set("Content-Type", "application/octet-stream")
		h.Set("Content-Length", strconv.FormatInt(wireSize(size), 10))
		h.Set("Content-Disposition", "attachment; filename=pocket.bin")
		b.transfers.Add(1)
		b.Unlock()
		protected := &frameWriter{raw: w, key: &b.key, turn: turn, kind: frameOutgoing}
		digest, err := copyExact(protected, reader, size, b.progress)
		if err != nil {
			err = errors.New("下载中断，请重新发起。")
		}
		b.finish("", digest, err)
		b.transfers.Done()
		b.Lock()
		return
	}
	problem(w, http.StatusConflict, "操作已完成或尚未在电脑上批准。")
}
