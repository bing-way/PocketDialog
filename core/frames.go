package main

import (
	"crypto/rand"
	"encoding/base64"
	"encoding/binary"
	"errors"
	"io"

	"golang.org/x/crypto/nacl/secretbox"
)

// The phone receives a fresh 32-byte session key in the QR fragment, never a query
// parameter. Secretbox protects payloads from passive inspection. The bootstrap page
// is still HTTP. This is NOT a replacement for TLS on an untrusted network.
const (
	frameRequest  byte = 1
	frameState    byte = 2
	frameOffer    byte = 3
	frameIncoming byte = 4
	frameOutgoing byte = 5
	blockSize          = 256 << 10
	prefix             = 9
	overhead           = 24 + secretbox.Overhead + prefix
)

func newKey() [32]byte {
	var key [32]byte
	if _, err := rand.Read(key[:]); err != nil {
		panic("entropy unavailable")
	}
	return key
}

func (b *bridge) secret() string { return base64.RawURLEncoding.EncodeToString(b.key[:]) }

func seal(key *[32]byte, kind byte, turn, part int, data []byte) []byte {
	var nonce [24]byte
	if _, err := rand.Read(nonce[:]); err != nil {
		panic("entropy unavailable")
	}
	msg := make([]byte, prefix+len(data))
	msg[0] = kind
	binary.BigEndian.PutUint32(msg[1:5], uint32(turn))
	binary.BigEndian.PutUint32(msg[5:9], uint32(part))
	copy(msg[prefix:], data)
	return secretbox.Seal(nonce[:], msg, &nonce, key)
}

func unseal(key *[32]byte, kind byte, turn, part int, box []byte) ([]byte, bool) {
	if len(box) < overhead {
		return nil, false
	}
	var nonce [24]byte
	copy(nonce[:], box[:24])
	msg, ok := secretbox.Open(nil, box[24:], &nonce, key)
	if !ok || len(msg) < prefix || msg[0] != kind || binary.BigEndian.Uint32(msg[1:5]) != uint32(turn) ||
		binary.BigEndian.Uint32(msg[5:9]) != uint32(part) {
		return nil, false
	}
	return msg[prefix:], true
}

func wireSize(size int64) int64 { return size + ((size+blockSize-1)/blockSize)*overhead }

type frameReader struct {
	raw         io.Reader
	key         *[32]byte
	remaining   int64
	turn, index int
	current     []byte
	kind        byte
}

func (r *frameReader) Read(dest []byte) (int, error) {
	if len(dest) == 0 {
		return 0, nil
	}
	if len(r.current) == 0 {
		if r.remaining <= 0 {
			return 0, io.EOF
		}
		n := min(r.remaining, int64(blockSize))
		buf := make([]byte, n+overhead)
		if _, err := io.ReadFull(r.raw, buf); err != nil {
			return 0, err
		}
		block, ok := unseal(r.key, r.kind, r.turn, r.index, buf)
		if !ok {
			return 0, errors.New("invalid file block")
		}
		r.current = block
		r.remaining -= n
		r.index++
	}
	n := copy(dest, r.current)
	r.current = r.current[n:]
	return n, nil
}

type frameWriter struct {
	raw         io.Writer
	key         *[32]byte
	turn, index int
	kind        byte
}

func (w *frameWriter) Write(p []byte) (int, error) {
	box := seal(w.key, w.kind, w.turn, w.index, p)
	n, err := w.raw.Write(box)
	if err != nil {
		return 0, err
	}
	if n != len(box) {
		return 0, io.ErrShortWrite
	}
	w.index++
	return len(p), nil
}
