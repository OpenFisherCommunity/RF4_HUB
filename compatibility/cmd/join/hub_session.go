//go:build windows

package main

import (
	"bufio"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/netip"
	"os"
	"path/filepath"
	"strings"
	"sync/atomic"
	"time"
	"unicode"
	"unsafe"

	"github.com/OpenFisherCommunity/RF4_HUB/compatibility/internal/joini18n"
	"golang.org/x/sys/windows"
)

// Hub 1.0 用隐藏会话启动游戏，不再打开 join 窗口。
// 明确的 --region 仍然优先；否则把 --lang / 语言环境变量交给网关，由账号偏好决定地区。
func sessionLaunchLocale(cli runtimeOverrides) launchLocale {
	env := runtimeOverridesFromEnv()
	if region, _ := firstOverride(cli.Region, env.Region); region != "" {
		return launchLocale{region: strings.ToUpper(region)}
	}
	lang, _ := firstOverride(cli.Language, env.Language)
	return launchLocale{language: joini18n.Normalize(lang)}
}

// One request per process. The input remains open until the parent cancels
// or acknowledges launch. Never put server errors or credentials on stdout.
type hubRequest struct {
	favoriteLogin
	Game, Ticket string
	Restore      bool
}

func (r hubRequest) valid(surface, world string, cli runtimeOverrides) bool {
	if r.Restore {
		return surface == "lan" && world == "" && cli.Server == "" && r == (hubRequest{Restore: true})
	}
	addr, err := netip.ParseAddrPort(r.Server)
	if err != nil || !addr.Addr().Is4() || addr.Port() == 0 || r.Server != cli.Server || r.Key != cli.ConfigKey ||
		r.World != world || strings.TrimSpace(r.Account) != r.Account || len([]rune(r.Account)) > 128 ||
		len([]rune(r.Password)) > 256 || strings.IndexFunc(r.Account+r.Password, unicode.IsControl) >= 0 ||
		((r.Password != "" || r.Ticket != "") && r.Account == "") ||
		(r.Ticket != "" && (r.Password != "" || len(r.Ticket) != 64 || strings.Trim(r.Ticket, "0123456789abcdefABCDEF") != "")) {
		return false
	}
	if surface == "hub" {
		return world != "" && r.Server == "127.0.0.1:443" && r.Key == "" && r.Game == ""
	}
	ip := addr.Addr()
	b := ip.As4()
	lan := ip.IsPrivate() || ip.IsLinkLocalUnicast() || b[0] == 25 || b[0] == 26 ||
		(b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 198 && (b[1] == 18 || b[1] == 19))
	return surface == "lan" && world == "" && lan && r.Key != "" && filepath.IsAbs(r.Game) &&
		strings.EqualFold(filepath.Base(r.Game), "rf4_x64.exe")
}

func readHubRequest(reader *bufio.Reader, surface, world string, cli runtimeOverrides) (hubRequest, bool) {
	data, err := reader.ReadSlice('\n')
	defer clear(data)
	var r hubRequest
	if err != nil || len(data) > 16384 || json.Unmarshal(data, &r) != nil || !r.valid(surface, world, cli) {
		return hubRequest{}, false
	}
	return r, true
}

func serveHubSession(input io.Reader, output io.Writer, args []string) int {
	if !managedJoin() {
		return 1
	}
	send := func(status string) { fmt.Fprintln(output, "RF4HUB/1 "+status) }
	send("ready")
	reader := bufio.NewReaderSize(input, 16384)
	surface, world := os.Getenv("RF4_HUB_SURFACE"), os.Getenv("RF4_HUB_WORLD_ID")
	cli, err := parseRuntimeOverrides(args)
	r, ok := readHubRequest(reader, surface, world, cli)
	if !ok || err != nil {
		send("invalid")
		return 1
	}
	if surface == "hub" {
		cwd, _ := os.Getwd()
		if managedLoginDir(os.Getenv("RF4_HUB_WORLD_ROOT"), world, cwd) == "" {
			send("invalid")
			return 1
		}
	}
	var canceled atomic.Bool
	go func() { _, _ = reader.ReadByte(); canceled.Store(true) }()
	name, _ := windows.UTF16PtrFromString("Local\\RF4Hub-Managed-Join")
	lock, err := windows.CreateMutex(nil, false, name)
	if lock != 0 {
		defer windows.CloseHandle(lock)
	}
	if err != nil || gameRunning() {
		send("busy")
		return 1
	}
	if r.Restore {
		if restoreManagedConnection() != nil {
			send("restoreFailed")
			return 2
		}
		send("restored")
		return 0
	}
	status := runHubSession(r, cli, canceled.Load, send)
	if status != "started" {
		send(status)
	}
	if status == "restoreFailed" {
		return 2
	}
	return 0
}

// Low-integrity executables cannot write to the normal user certificate store
// or game profile. Diagnose this before asking for credentials or consent.
func lowIntegrityProcess() bool {
	var label struct {
		windows.Tokenmandatorylabel
		sid [68]byte // SECURITY_MAX_SID_SIZE
	}
	var size uint32
	err := windows.GetTokenInformation(windows.GetCurrentProcessToken(), windows.TokenIntegrityLevel,
		(*byte)(unsafe.Pointer(&label)), uint32(unsafe.Sizeof(label)), &size)
	if err != nil || label.Label.Sid == nil {
		return false
	}
	return restrictedLabel(label.Label.Sid)
}

func restrictedLabel(sid *windows.SID) bool {
	return sid.IsWellKnown(windows.WinLowLabelSid) || sid.IsWellKnown(windows.WinUntrustedLabelSid)
}

func runHubSession(r hubRequest, cli runtimeOverrides, canceled func() bool, send func(string)) (status string) {
	if lowIntegrityProcess() {
		return "lowIntegrity"
	}
	local, path := loadConfig()
	if r.World != "" {
		expected := filepath.Join(exeDir(), "join.json")
		if !strings.EqualFold(expected, path) {
			return "invalid"
		}
		r.Game = local.GamePath
		if r.Account == "" {
			r.Account = local.Account
		}
	}
	if r.Account == "" {
		return "credentials"
	}
	if !isGameExe(r.Game) || steamAPI64LaunchWarning(r.Game) != "" {
		return "game"
	}
	if canceled() {
		return "canceled"
	}
	send("identity")
	resolved, err := newRuntimeResolver().resolve(local, cli, true)
	if err != nil || !r.accepts(resolved) {
		return "identityFailed"
	}
	cfg := resolved.Config
	cfg.Account, cfg.GamePath = r.Account, r.Game
	if canceled() {
		return "canceled"
	}
	send("auth")
	var session launcherSession
	if r.Password == "" && r.Ticket == "" {
		// A cached leaf from a different world must never authorize loopback.
		session, err = loadLoginSession(loginCachePath())
		if err != nil || sessionMatches(session, cfg, r.Account, time.Now()) != nil {
			return "credentials"
		}
	} else {
		cfg, session, _, err = loginWithTicket(cfg, r.Account, r.Password, r.Ticket)
		if err != nil {
			var banned *accountBanError
			switch {
			case errors.As(err, &banned):
				return "disabled"
			case r.Ticket != "":
				return "invitation"
			case errors.Is(err, errInvalidCredentials):
				return "denied"
			default:
				return "gateway"
			}
		}
	}
	if canceled() {
		return "canceled"
	}
	send("connection")
	if restoreManagedConnection() != nil {
		return "restoreFailed"
	}
	defer func() {
		if restoreManagedConnection() != nil {
			status = "restoreFailed"
		}
	}()
	var proxy *localProxy
	defer func() {
		if proxy != nil {
			proxy.Close()
		}
	}()
	exited := make(chan struct{})
	result := executeGameLaunch(launchRequest{
		Locale: sessionLaunchLocale(cli), Base: cfg, SessionBase: cfg, ConfigPath: path,
		ServerLocked: true, ServerText: r.Server, AccountText: r.Account, GameText: r.Game,
		Session: session, IsClosed: canceled,
		EnsureLoginProxy: func(plan connectionPlan, port int, cert string) error {
			if !plan.UseProxy {
				return nil
			}
			var proxyErr error
			proxy, proxyErr = startLoginProxy(plan.ProxyHost, port, cert)
			return proxyErr
		},
		OnGameExit: func(int, error) { close(exited) },
	})
	if !result.Launched {
		switch {
		case canceled():
			return "canceled"
		case result.InvalidSession:
			clearLoginSessionCache()
			if r.Ticket != "" {
				return "invitation"
			}
			return "expired"
		case result.Field == targetGame:
			return "game"
		case result.Field == targetServer:
			return "gateway"
		case result.PopupErr != "":
			return "earlyExit"
		case result.FailureCode != "":
			return result.FailureCode
		default:
			return "launchFailed"
		}
	}
	// Closing Hub after this point must not tear down a running game.
	send("started")
	<-exited
	return "started"
}
