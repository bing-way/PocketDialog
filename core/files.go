package main

import (
	"bytes"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strings"
	"unicode"
	"unicode/utf8"
)

const maxBytes int64 = 128 << 20

// An offer is metadata. No client path can be used for a file operation.
func safeLeaf(name string) bool {
	if !utf8.ValidString(name) || len(name) == 0 || len(name) > 160 ||
		len([]rune(name)) > 92 || !filepath.IsLocal(name) || filepath.Base(name) != name ||
		strings.ContainsAny(name, "/\\:*?\"<>|") || strings.Trim(name, ". ") != name {
		return false
	}
	for _, r := range name {
		if unicode.IsControl(r) || unicode.Is(unicode.Cf, r) || r == unicode.ReplacementChar ||
			r == '\u2028' || r == '\u2029' {
			return false
		}
	}
	base, _, _ := strings.Cut(name, ".")
	switch strings.ToUpper(strings.TrimSpace(base)) {
	case "CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$":
		return false
	}
	b := strings.ToUpper(strings.TrimSpace(base))
	if (strings.HasPrefix(b, "COM") || strings.HasPrefix(b, "LPT")) && len([]rune(b)) == 4 && strings.ContainsAny(b[3:], "0123456789¹²³") {
		return false
	}
	return true
}

func incomingType(name string) bool {
	switch strings.ToLower(filepath.Ext(name)) {
	case ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heif", ".heic", ".avif", ".bmp",
		".mp4", ".mov", ".m4v", ".pdf", ".txt":
		return true
	}
	return false
}

// Cheap type mismatch detection, not a malware scanner.
func looksLike(name string, head []byte) bool {
	start := func(s string) bool { return bytes.HasPrefix(head, []byte(s)) }
	box := func() bool { return len(head) >= 12 && string(head[4:8]) == "ftyp" }
	switch strings.ToLower(filepath.Ext(name)) {
	case ".jpg", ".jpeg":
		return start("\xff\xd8\xff")
	case ".png":
		return start("\x89PNG\r\n\x1a\n")
	case ".gif":
		return start("GIF87a") || start("GIF89a")
	case ".bmp":
		return start("BM")
	case ".webp":
		return start("RIFF") && len(head) > 11 && string(head[8:12]) == "WEBP"
	case ".avif", ".heif", ".heic", ".mp4", ".m4v":
		return box()
	case ".mov":
		return box() || (len(head) >= 8 && (string(head[4:8]) == "moov" || string(head[4:8]) == "mdat"))
	case ".pdf":
		return start("%PDF-")
	case ".txt":
		return !bytes.Contains(head, []byte{0}) && !start("MZ")
	}
	return false
}

func openSource(path string) (*os.File, os.FileInfo, error) {
	if !filepath.IsAbs(path) || !safeLeaf(filepath.Base(path)) || strings.HasPrefix(path, "\\\\") {
		return nil, nil, errors.New("请选择本地普通文件，文件名不能含隐藏控制字符或特殊路径。")
	}
	st, err := os.Lstat(path)
	if err != nil || !st.Mode().IsRegular() || st.Size() <= 0 || st.Size() > maxBytes {
		return nil, nil, errors.New("文件不存在、为空、不是普通文件或超过 128 MiB。")
	}
	f, err := os.Open(path)
	if err != nil {
		return nil, nil, errors.New("文件正被占用，稍后重试。")
	}
	info, err := f.Stat()
	if err != nil || !os.SameFile(info, st) || info.Size() != st.Size() || info.ModTime() != st.ModTime() {
		f.Close()
		return nil, nil, errors.New("文件刚刚发生变化，请重新选择。")
	}
	return f, info, nil
}

// The new, randomly named folder is allocated by the receiver, never by the phone.
// A cancelled or truncated transfer leaves no final filename or incomplete file.
func receiveFile(dir, name string, size int64, src io.Reader, progress func(int64), cancelled func() bool) (string, string, error) {
	if !safeLeaf(name) || !incomingType(name) || size < 1 || size > maxBytes {
		return "", "", errors.New("文件名或大小不支持。")
	}
	folder, err := os.MkdirTemp(dir, "in-")
	if err != nil {
		return "", "", errors.New("无法建立收件目录。")
	}
	final := filepath.Join(folder, name)
	temp := filepath.Join(folder, ".partial")
	done := false
	defer func() {
		if !done {
			os.Remove(temp)
			os.Remove(folder)
		}
	}()
	if len([]rune(final)) > 245 {
		return "", "", errors.New("路径太长，请给文件改个短名字。")
	}
	out, err := os.OpenFile(temp, os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0600)
	if err != nil {
		return "", "", errors.New("无法写入收件目录。")
	}
	defer out.Close()
	header := make([]byte, min(int64(64), size))
	if _, err = io.ReadFull(src, header); err != nil {
		return "", "", errors.New("连接中断，文件未保存。")
	}
	if !looksLike(name, header) {
		return "", "", errors.New("文件头与后缀不符，已停止接收。")
	}
	digest, err := copyExact(out, io.MultiReader(bytes.NewReader(header), src), size, progress)
	if err != nil || out.Sync() != nil || out.Close() != nil || cancelled() {
		return "", "", errors.New("写入未完成，文件已舍弃。")
	}
	if _, err = os.Lstat(final); !os.IsNotExist(err) {
		return "", "", errors.New("文件名已被占用。")
	}
	if err = os.Rename(temp, final); err != nil {
		return "", "", fmt.Errorf("无法完成保存，请检查磁盘空间。")
	}
	done = true
	return final, digest, nil
}
