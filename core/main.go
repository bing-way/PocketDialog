// pocket-core is a short-lived, single-device HTTP server. Its parent owns stdin.
// There is no management port, service registration, public relay or settings file.
package main

import (
	"bufio"
	"bytes"
	"encoding/json"
	"errors"
	"io"
	"log"
	"net"
	"net/http"
	"os"
	"sync"
	"time"
)

const ttl = 10 * time.Minute

func localInterface(ip string) (*net.IPNet, error) {
	addr := net.ParseIP(ip)
	if ip == "127.0.0.1" {
		return &net.IPNet{IP: addr.To4(), Mask: net.CIDRMask(32, 32)}, nil
	}
	if addr == nil || addr.To4() == nil || addr.String() != ip || !addr.IsPrivate() {
		return nil, errors.New("请使用本机体验或一个私有 IPv4 地址。")
	}
	ints, _ := net.Interfaces()
	for _, dev := range ints {
		if dev.Flags&net.FlagUp == 0 || dev.Flags&net.FlagLoopback != 0 {
			continue
		}
		addrs, _ := dev.Addrs()
		for _, a := range addrs {
			n, ok := a.(*net.IPNet)
			if ok && n.IP.Equal(addr) {
				ones, bits := n.Mask.Size()
				if bits == 32 && ones >= 8 {
					return n, nil
				}
			}
		}
	}
	return nil, errors.New("此网卡不可用，请检查 Wi-Fi。")
}

func run(in io.Reader, out io.Writer, lifetime time.Duration) error {
	enc := json.NewEncoder(out)
	var mu sync.Mutex
	send := func(e event) { mu.Lock(); defer mu.Unlock(); enc.Encode(e) }
	sc := bufio.NewScanner(in)
	if !sc.Scan() {
		return nil
	}
	var first command
	if err := json.Unmarshal(bytes.TrimPrefix(sc.Bytes(), []byte{0xef, 0xbb, 0xbf}), &first); err != nil || first.Action != "start" {
		return errors.New("启动参数无效。")
	}
	netmask, err := localInterface(first.Bind)
	if err != nil {
		return err
	}
	l, err := net.Listen("tcp4", net.JoinHostPort(first.Bind, "0"))
	if err != nil {
		return errors.New("无法在所选网卡上开始，请重试。")
	}
	defer l.Close()
	b := &bridge{host: l.Addr().String(), key: newKey(), subnet: netmask, expires: time.Now().Add(lifetime), send: send}
	defer b.close()
	if err = b.begin(first); err != nil {
		return err
	}
	srv := &http.Server{
		Handler: b, ReadHeaderTimeout: 6 * time.Second, ReadTimeout: 4 * time.Minute, WriteTimeout: 5 * time.Minute,
		IdleTimeout: 16 * time.Second, MaxHeaderBytes: 8192, ErrorLog: log.New(io.Discard, "", 0),
	}
	failed := make(chan error, 1)
	go func() { failed <- srv.Serve(l) }()
	commands := make(chan command)
	quit := make(chan struct{})
	defer close(quit)
	go func() {
		defer close(commands)
		for sc.Scan() {
			var c command
			if json.Unmarshal(sc.Bytes(), &c) != nil || c.Action == "stop" {
				return
			}
			select {
			case commands <- c:
			case <-quit:
				return
			}
		}
	}()
	timer := time.NewTimer(lifetime)
	defer timer.Stop()
	defer func() {
		b.Lock()
		b.stopped = true
		b.Unlock()
		srv.Close()
	}()
	for {
		select {
		case c, ok := <-commands:
			if !ok {
				return nil
			}
			switch c.Action {
			case "allow":
				b.allow(c.Turn)
			case "new":
				if err = b.begin(c); err != nil {
					return err
				}
			}
		case <-timer.C:
			send(event{state: state{Phase: "expired", Message: "十分钟已到，已断开。"}})
			return nil
		case <-failed:
			return errors.New("网络连接已结束，请重新生成二维码。")
		}
	}
}

func main() {
	if err := run(os.Stdin, os.Stdout, ttl); err != nil {
		json.NewEncoder(os.Stdout).Encode(event{state: state{Phase: "error", Message: err.Error()}})
		os.Exit(1)
	}
}
