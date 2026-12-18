package main

import (
	"context"
	"net/http"
	"net/http/httptest"
	"testing"
)

func TestManagedCreditsAndLocalResolution(t *testing.T) {
	t.Setenv("RF4_HUB_MANAGED", "1")
	t.Setenv("RF4_HUB_LOCAL_ONLY", "1")
	server := httptest.NewServer(http.HandlerFunc(func(http.ResponseWriter, *http.Request) {
		t.Error("managed credits attempted to contact a remote source")
	}))
	defer server.Close()
	dir := t.TempDir()
	entry := creditEntry{Login: "demo", AvatarURL: server.URL}
	result := fetchDynamicCredits(context.Background(), server.Client(), dir, []creditEntry{entry},
		&creditsFetchConfig{RepoAPIURLs: []string{server.URL}, MirrorURLs: []string{server.URL}})
	if len(result.Entries) != 1 || result.Source != creditsSourceBuiltin {
		t.Fatal("missing bundled credits")
	}
	if _, err := loadOrFetchAvatarPNG(context.Background(), server.Client(), dir, entry); err == nil {
		t.Fatal("unexpected remote avatar")
	}
	for _, host := range []string{"127.0.0.1", "192.168.1.10", "10.0.0.3"} {
		if _, err := resolveHostIP(host); err != nil {
			t.Fatal(err)
		}
	}
	for _, host := range []string{"github.com", "8.8.8.8", "25.1.2.3"} {
		if _, err := resolveHostIP(host); err == nil {
			t.Fatal("external address accepted")
		}
	}
}
