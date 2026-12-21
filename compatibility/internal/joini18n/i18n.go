package joini18n

import (
	"fmt"
	"regexp"
	"strings"
)

// Default is the source language used by the join launcher UI.
const Default = "zh"

type Language struct {
	Code   string
	Native string
}

var supported = []Language{
	{Code: "zh", Native: "简体中文"},
	{Code: "en", Native: "English"},
	{Code: "fr", Native: "Français"},
	{Code: "ru", Native: "Русский"},
	{Code: "pt", Native: "Português (Brasil)"},
}

// Supported returns the languages shared with the launcher control panel.
func Supported() []Language {
	out := make([]Language, len(supported))
	copy(out, supported)
	return out
}

func IsSupported(code string) bool {
	for _, lang := range supported {
		if lang.Code == code {
			return true
		}
	}
	return false
}

func Native(code string) string {
	for _, lang := range supported {
		if lang.Code == code {
			return lang.Native
		}
	}
	return Native(Default)
}

func Next(code string) string {
	code = Normalize(code)
	for i, lang := range supported {
		if lang.Code == code {
			return supported[(i+1)%len(supported)].Code
		}
	}
	return Default
}

// Normalize accepts common locale tags as well as the UI language codes.
func Normalize(tag string) string {
	tag = strings.ToLower(strings.TrimSpace(tag))
	if i := strings.IndexAny(tag, "_,;"); i >= 0 {
		tag = tag[:i]
	}
	if i := strings.IndexByte(tag, '-'); i >= 0 {
		tag = tag[:i]
	}
	switch tag {
	case "zh", "chs", "cn":
		return "zh"
	case "en":
		return "en"
	case "fr":
		return "fr"
	case "ru":
		return "ru"
	case "pt":
		return "pt"
	default:
		return ""
	}
}

// Resolve applies the join launcher preference order: CLI > env > saved > OS > zh.
func Resolve(cli, env, saved, system string) string {
	for _, value := range []string{cli, env, saved, system} {
		if code := Normalize(value); code != "" {
			return code
		}
	}
	return Default
}

func primaryLanguageSubtag(tag string) string {
	tag = strings.ToLower(strings.TrimSpace(tag))
	if i := strings.IndexAny(tag, "_,;-."); i >= 0 {
		tag = tag[:i]
	}
	return tag
}

// ReconcileStartupLanguage 处理系统语言变化。旧配置没有系统语言基准时，
// 保留玩家手动选择的语言，只初始化系统基准；系统基准确实变化时清空手动语言。
// changed 为 true 表示返回值与输入不同，调用方需要持久化配置。
func ReconcileStartupLanguage(savedLanguage, savedSystem, currentSystem string) (language, system string, changed bool) {
	current := primaryLanguageSubtag(currentSystem)
	if current == "" {
		return savedLanguage, savedSystem, false
	}
	previous := primaryLanguageSubtag(savedSystem)
	switch {
	case previous == "":
		return savedLanguage, current, true
	case previous != current:
		return "", current, true
	default:
		return savedLanguage, savedSystem, false
	}
}

type translation struct {
	En string
	Fr string
	Ru string
	Pt string
}

// Text translates a complete user-facing string. The Chinese source is the key
// so existing join error paths can be localized at their display boundary
// without duplicating a second technical error model.
func Text(lang, source string) string {
	lang = Normalize(lang)
	if lang == "" {
		lang = Default
	}
	if lang == Default {
		return source
	}
	if item, ok := catalog[source]; ok {
		return item.forLanguage(lang, source)
	}
	for _, rule := range textRules {
		match := rule.pattern.FindStringSubmatch(source)
		if match == nil {
			continue
		}
		if rule.post != nil {
			return rule.post(lang, match)
		}
		return fillTemplate(rule.text.forLanguage(lang, source), match)
	}
	return source
}

func translateJoinedList(lang, raw, splitSep, joinSep string) string {
	parts := strings.Split(raw, splitSep)
	out := make([]string, 0, len(parts))
	for _, p := range parts {
		p = strings.TrimSpace(p)
		if p != "" {
			out = append(out, Text(lang, p))
		}
	}
	return strings.Join(out, joinSep)
}

// Sprintf localizes a format string before formatting runtime values.
func Sprintf(lang, format string, args ...any) string {
	return fmt.Sprintf(Text(lang, format), args...)
}

func (t translation) forLanguage(lang, fallback string) string {
	var value string
	switch lang {
	case "en":
		value = t.En
	case "fr":
		value = t.Fr
	case "ru":
		value = t.Ru
	case "pt":
		value = t.Pt
	}
	if value == "" && lang != "en" {
		value = t.En
	}
	if value == "" {
		return fallback
	}
	return value
}

type textRule struct {
	pattern *regexp.Regexp
	text    translation
	post    func(lang string, match []string) string
}

func fillTemplate(template string, match []string) string {
	for i := len(match) - 1; i >= 1; i-- {
		template = strings.ReplaceAll(template, fmt.Sprintf("${%d}", i), match[i])
	}
	return template
}

var textRules []textRule

func init() {
	textRules = []textRule{
		{
			pattern: regexp.MustCompile(`^已登录 · (.*)$`),
			text: translation{
				En: "Signed in · ${1}",
				Fr: "Connecté · ${1}",
				Ru: "Вход выполнен · ${1}",
				Pt: "Conectado · ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^内置配置 · (.*)$`),
			text: translation{
				En: "Built-in config · ${1}",
				Fr: "Config intégrée · ${1}",
				Ru: "Встроенная конфигурация · ${1}",
				Pt: "Configuração interna · ${1}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Built-in config · ${1}",
					Fr: "Config intégrée · ${1}",
					Ru: "Встроенная конфигурация · ${1}",
					Pt: "Configuração interna · ${1}",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
			},
		},
		{
			pattern: regexp.MustCompile(`^已选择并保存：(.*)$`),
			text: translation{
				En: "Selected and saved: ${1}",
				Fr: "Sélectionné et enregistré : ${1}",
				Ru: "Выбрано и сохранено: ${1}",
				Pt: "Selecionado e salvo: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^已自动识别游戏目录：(.*)$`),
			text: translation{
				En: "Detected game directory: ${1}",
				Fr: "Dossier du jeu détecté : ${1}",
				Ru: "Папка игры найдена: ${1}",
				Pt: "Pasta do jogo detectada: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^保存配置失败: (.*)$`),
			text: translation{
				En: "Failed to save configuration: ${1}",
				Fr: "Échec de l’enregistrement de la configuration : ${1}",
				Ru: "Не удалось сохранить конфигурацию: ${1}",
				Pt: "Falha ao salvar a configuração: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^登录失败：(.*)；已使用有效期内的本地登录缓存，可主动启动游戏$`),
			text: translation{
				En: "Sign-in failed: ${1}. A valid local session was used; you can start the game.",
				Fr: "Connexion impossible : ${1}. Une session locale valide a été utilisée ; vous pouvez lancer le jeu.",
				Ru: "Не удалось войти: ${1}. Использован действующий локальный сеанс; игру можно запустить.",
				Pt: "Falha no login: ${1}. Uma sessão local válida foi usada; você pode iniciar o jogo.",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Sign-in failed: ${1}. A valid local session was used; you can start the game.",
					Fr: "Connexion impossible : ${1}. Une session locale valide a été utilisée ; vous pouvez lancer le jeu.",
					Ru: "Не удалось войти: ${1}. Использован действующий локальный сеанс; игру можно запустить.",
					Pt: "Falha no login: ${1}. Uma sessão local válida foi usada; você pode iniciar o jogo.",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
			},
		},
		{
			pattern: regexp.MustCompile(`^解析服务器配置失败: (.*)$`),
			text: translation{
				En: "Failed to resolve server configuration: ${1}",
				Fr: "Échec de la résolution de la configuration serveur : ${1}",
				Ru: "Не удалось определить конфигурацию сервера: ${1}",
				Pt: "Falha ao resolver a configuração do servidor: ${1}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Failed to resolve server configuration: ${1}",
					Fr: "Échec de la résolution de la configuration serveur : ${1}",
					Ru: "Не удалось определить конфигурацию сервера: ${1}",
					Pt: "Falha ao resolver a configuração do servidor: ${1}",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
			},
		},
		{
			pattern: regexp.MustCompile(`^游戏目录不存在或无法访问（网络盘/离线盘会超时）: (.*)$`),
			text: translation{
				En: "Game directory does not exist or is inaccessible (network/offline drives may time out): ${1}",
				Fr: "Le dossier du jeu est introuvable ou inaccessible (les lecteurs réseau/hors ligne peuvent expirer) : ${1}",
				Ru: "Папка игры не существует или недоступна (сетевые/автономные диски могут не отвечать): ${1}",
				Pt: "A pasta do jogo não existe ou está inacessível (unidades de rede/offline podem expirar): ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^目录下没有 rf4_x64\.exe: (.*)$`),
			text: translation{
				En: "rf4_x64.exe was not found in the directory: ${1}",
				Fr: "rf4_x64.exe est absent du dossier : ${1}",
				Ru: "В папке нет rf4_x64.exe: ${1}",
				Pt: "rf4_x64.exe não foi encontrado na pasta: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^创建服务器配置窗口失败: (.*)$`),
			text: translation{
				En: "Failed to create the server settings window: ${1}",
				Fr: "Échec de la création de la fenêtre de configuration serveur : ${1}",
				Ru: "Не удалось создать окно настроек сервера: ${1}",
				Pt: "Falha ao criar a janela de configuração do servidor: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^程序发生异常：(.*)$`),
			text: translation{
				En: "The program encountered an error: ${1}",
				Fr: "Le programme a rencontré une erreur : ${1}",
				Ru: "В программе произошла ошибка: ${1}",
				Pt: "O programa encontrou um erro: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^已修复 (.*)；部分失败：(.*)$`),
			text: translation{
				En: "Fixed ${1}; partially failed: ${2}",
				Fr: "Corrigé : ${1} ; échecs partiels : ${2}",
				Ru: "Исправлено: ${1}; частичные ошибки: ${2}",
				Pt: "Corrigido ${1}; falhou em parte: ${2}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Fixed ${1}; partially failed: ${2}",
					Fr: "Corrigé : ${1} ; échecs partiels : ${2}",
					Ru: "Исправлено: ${1}; частичные ошибки: ${2}",
					Pt: "Corrigido ${1}; falhou em parte: ${2}",
				}.forLanguage(lang, match[0])
				t = strings.ReplaceAll(t, "${1}", translateJoinedList(lang, match[1], "、", ", "))
				return strings.ReplaceAll(t, "${2}", translateJoinedList(lang, match[2], "；", "; "))
			},
		},
		{
			pattern: regexp.MustCompile(`^修复失败：(.*)$`),
			text: translation{
				En: "Repair failed: ${1}",
				Fr: "Échec de la réparation : ${1}",
				Ru: "Не удалось исправить: ${1}",
				Pt: "Falha no reparo: ${1}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Repair failed: ${1}",
					Fr: "Échec de la réparation : ${1}",
					Ru: "Не удалось исправить: ${1}",
					Pt: "Falha no reparo: ${1}",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", translateJoinedList(lang, match[1], "；", "; "))
			},
		},
		{
			pattern: regexp.MustCompile(`^已自动修复：(.*)$`),
			text: translation{
				En: "Repaired automatically: ${1}",
				Fr: "Réparé automatiquement : ${1}",
				Ru: "Исправлено автоматически: ${1}",
				Pt: "Reparado automaticamente: ${1}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Repaired automatically: ${1}",
					Fr: "Réparé automatiquement : ${1}",
					Ru: "Исправлено автоматически: ${1}",
					Pt: "Reparado automaticamente: ${1}",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", translateJoinedList(lang, match[1], "、", ", "))
			},
		},
		{
			pattern: regexp.MustCompile(`^无法解析地址 (.*)，请检查服务器地址是否正确$`),
			text: translation{
				En: "Could not resolve ${1}. Check the server address.",
				Fr: "Impossible de résoudre ${1}. Vérifiez l’adresse du serveur.",
				Ru: "Не удалось разрешить ${1}. Проверьте адрес сервера.",
				Pt: "Não foi possível resolver ${1}. Confira o endereço do servidor.",
			},
		},
		{
			pattern: regexp.MustCompile(`^无法连接本地服务端 (.*)（请确认.*）$`),
			text: translation{
				En: "Cannot connect to the local server at ${1}. Make sure the local server is running.",
				Fr: "Impossible de joindre le serveur local à ${1}. Vérifiez que le serveur local est démarré.",
				Ru: "Не удалось подключиться к локальному серверу ${1}. Убедитесь, что локальный сервер запущен.",
				Pt: "Não foi possível conectar ao servidor local em ${1}. Confirme que o servidor local está em execução.",
			},
		},
		{
			pattern: regexp.MustCompile(`^无法连接局域网服务端 (.*)（请确认.*）$`),
			text: translation{
				En: "Cannot connect to the LAN server at ${1}. Make sure the host server is running and firewall allows the port.",
				Fr: "Impossible de joindre le serveur LAN à ${1}. Vérifiez que le serveur hôte fonctionne et que le pare-feu autorise le port.",
				Ru: "Не удалось подключиться к серверу LAN ${1}. Убедитесь, что сервер запущен и порт открыт в брандмауэре.",
				Pt: "Não foi possível conectar ao servidor LAN em ${1}. Confirme que o servidor do anfitrião está ligado e que o firewall libera a porta.",
			},
		},
		{
			pattern: regexp.MustCompile(`^已连通本地服务端 (.*)（延迟 (.*) ms）$`),
			text: translation{
				En: "Connected to the local server at ${1} (${2} ms)",
				Fr: "Serveur local ${1} joignable (${2} ms)",
				Ru: "Подключение к локальному серверу ${1} установлено (${2} мс)",
				Pt: "Conectado ao servidor local em ${1} (${2} ms)",
			},
		},
		{
			pattern: regexp.MustCompile(`^已连通局域网服务端 (.*)（延迟 (.*) ms）$`),
			text: translation{
				En: "Connected to the LAN server at ${1} (${2} ms)",
				Fr: "Serveur LAN ${1} joignable (${2} ms)",
				Ru: "Подключение к серверу LAN ${1} установлено (${2} мс)",
				Pt: "Conectado ao servidor LAN em ${1} (${2} ms)",
			},
		},
		{
			pattern: regexp.MustCompile(`^Hosts 已配置，但系统 DNS 仍解析为 (.*)（可一键刷新 DNS 缓存）$`),
			text: translation{
				En: "Hosts is configured, but system DNS still resolves to ${1} (DNS cache can be refreshed automatically)",
				Fr: "Hosts est configuré, mais le DNS système résout encore ${1} (le cache DNS peut être actualisé automatiquement)",
				Ru: "Hosts настроен, но системный DNS всё ещё разрешает ${1} (кэш DNS можно обновить автоматически)",
				Pt: "O Hosts está configurado, mas o DNS do sistema ainda resolve para ${1} (o cache de DNS pode ser atualizado automaticamente)",
			},
		},
		{
			pattern: regexp.MustCompile(`^证书加载失败：(.*)$`),
			text: translation{
				En: "Failed to load certificate: ${1}",
				Fr: "Échec du chargement du certificat : ${1}",
				Ru: "Не удалось загрузить сертификат: ${1}",
				Pt: "Falha ao carregar o certificado: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^证书文件不可用（(.*)）$`),
			text: translation{
				En: "Certificate file is unavailable (${1})",
				Fr: "Fichier de certificat indisponible (${1})",
				Ru: "Файл сертификата недоступен (${1})",
				Pt: "O arquivo do certificado está indisponível (${1})",
			},
		},
		{
			pattern: regexp.MustCompile(`^证书已于 (.*) 过期，请联系服主更新证书$`),
			text: translation{
				En: "The certificate expired on ${1}. Ask the server owner to update it.",
				Fr: "Le certificat a expiré le ${1}. Demandez au propriétaire du serveur de le renouveler.",
				Ru: "Срок действия сертификата истёк ${1}. Попросите владельца сервера обновить его.",
				Pt: "O certificado expirou em ${1}. Peça ao dono do servidor para atualizá-lo.",
			},
		},
		{
			pattern: regexp.MustCompile(`^已信任且有效（到期 (.*)）$`),
			text: translation{
				En: "Trusted and valid (expires ${1})",
				Fr: "Approuvé et valide (expire le ${1})",
				Ru: "Доверенный и действительный (до ${1})",
				Pt: "Confiável e válido (expira em ${1})",
			},
		},
		{
			pattern: regexp.MustCompile(`^无法写入 (.*)（(.*)）$`),
			text: translation{
				En: "Cannot write to ${1} (${2})",
				Fr: "Impossible d’écrire dans ${1} (${2})",
				Ru: "Не удалось записать в ${1} (${2})",
				Pt: "Não foi possível gravar em ${1} (${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机登录代理正在运行（→ (.*):([0-9]+)）$`),
			text: translation{
				En: "Local sign-in proxy is running (→ ${1}:${2})",
				Fr: "Le proxy de connexion local fonctionne (→ ${1}:${2})",
				Ru: "Локальный прокси входа работает (→ ${1}:${2})",
				Pt: "O proxy local de login está em execução (→ ${1}:${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^直连远端 (.*):443，无需占用本机 443$`),
			text: translation{
				En: "Direct connection to remote ${1}:443; local port 443 is not required",
				Fr: "Connexion directe au serveur distant ${1}:443 ; le port local 443 n’est pas nécessaire",
				Ru: "Прямое подключение к ${1}:443; локальный порт 443 не требуется",
				Pt: "Conexão direta com o remoto ${1}:443; a porta local 443 não é necessária",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机网关 (.*) 未监听，请先启动服务端$`),
			text: translation{
				En: "Local gateway ${1} is not listening. Start the server first.",
				Fr: "La passerelle locale ${1} n’écoute pas. Démarrez d’abord le serveur.",
				Ru: "Локальный шлюз ${1} не прослушивается. Сначала запустите сервер.",
				Pt: "O gateway local ${1} não está escutando. Inicie o servidor primeiro.",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机网关 (.*) 监听正常$`),
			text: translation{
				En: "Local gateway ${1} is listening",
				Fr: "La passerelle locale ${1} écoute correctement",
				Ru: "Локальный шлюз ${1} работает",
				Pt: "O gateway local ${1} está escutando",
			},
		},
		{
			pattern: regexp.MustCompile(`^未配置目录，已自动检测到：(.*)$`),
			text: translation{
				En: "No directory configured; detected automatically: ${1}",
				Fr: "Aucun dossier configuré ; détecté automatiquement : ${1}",
				Ru: "Папка не задана; найдена автоматически: ${1}",
				Pt: "Nenhuma pasta configurada; detectada automaticamente: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^客户端 DLL 检查失败：(.*)$`),
			text: translation{
				En: "Client DLL check failed: ${1}",
				Fr: "Échec de la vérification de la DLL client : ${1}",
				Ru: "Ошибка проверки DLL клиента: ${1}",
				Pt: "Falha na verificação da DLL do cliente: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^无法读取配置文件（(.*)），可一键恢复默认$`),
			text: translation{
				En: "Cannot read the configuration file (${1}). Defaults can be restored automatically.",
				Fr: "Impossible de lire le fichier de configuration (${1}). Les valeurs par défaut peuvent être restaurées automatiquement.",
				Ru: "Не удалось прочитать файл конфигурации (${1}). Настройки по умолчанию можно восстановить автоматически.",
				Pt: "Não foi possível ler o arquivo de configuração (${1}). Os padrões podem ser restaurados automaticamente.",
			},
		},
		{
			pattern: regexp.MustCompile(`^本地 join\.json 内容异常（(.*)），可一键重置$`),
			text: translation{
				En: "Local join.json is invalid (${1}) and can be reset automatically",
				Fr: "Le fichier join.json local est invalide (${1}) et peut être réinitialisé automatiquement",
				Ru: "Локальный join.json содержит ошибку (${1}); его можно автоматически сбросить",
				Pt: "O join.json local é inválido (${1}) e pode ser redefinido automaticamente",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机 443 已由服务端 (.*) \(PID ([0-9]+)\) 正常监听$`),
			text: translation{
				En: "Local port 443 is actively listened by server ${1} (PID ${2})",
				Fr: "Le port local 443 est bien écouté par le serveur ${1} (PID ${2})",
				Ru: "Локальный порт 443 прослушивается сервером ${1} (PID ${2})",
				Pt: "A porta local 443 está sendo usada pelo servidor ${1} (PID ${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机 443 不是服务端占用，正被 (.*) \(PID ([0-9]+)\) 占用；请先在任务管理器或执行 taskkill /F /PID ([0-9]+) 杀掉该进程后重试$`),
			text: translation{
				En: "Local port 443 is NOT used by the server; it is occupied by ${1} (PID ${2}). Kill it in Task Manager or run taskkill /F /PID ${3} and retry.",
				Fr: "Le port local 443 n’est PAS utilisé par le serveur mais par ${1} (PID ${2}). Terminez-le via le Gestionnaire des tâches ou taskkill /F /PID ${3} et réessayez.",
				Ru: "Локальный порт 443 занят НЕ сервером, а процессом ${1} (PID ${2}). Завершите его в Диспетчере задач или через taskkill /F /PID ${3} и повторите.",
				Pt: "A porta local 443 não está com o servidor; ela está ocupada por ${1} (PID ${2}). Encerre no Gerenciador de Tarefas ou rode taskkill /F /PID ${3} e tente de novo.",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机 443 被 (.*) \(PID ([0-9]+)\) 占用，登录代理无法启动；请先在任务管理器或执行 taskkill /F /PID ([0-9]+) 杀掉该进程后重试$`),
			text: translation{
				En: "Local port 443 is occupied by ${1} (PID ${2}), blocking the login proxy. Kill it in Task Manager or run taskkill /F /PID ${3} and retry.",
				Fr: "Le port local 443 est occupé par ${1} (PID ${2}), bloquant le proxy. Terminez-le via le Gestionnaire des tâches ou taskkill /F /PID ${3} et réessayez.",
				Ru: "Локальный порт 443 занят процессом ${1} (PID ${2}); прокси входа не может запуститься. Завершите его или выполните taskkill /F /PID ${3} и повторите.",
				Pt: "A porta local 443 está ocupada por ${1} (PID ${2}) e bloqueia o proxy de login. Encerre no Gerenciador de Tarefas ou rode taskkill /F /PID ${3} e tente de novo.",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机 443 被本地服务端 (.*) \(PID ([0-9]+)\) 占用，无法启动 443 代理；请先停止本地服务端或执行 taskkill /F /PID ([0-9]+) 后重试$`),
			text: translation{
				En: "Local port 443 is occupied by local server ${1} (PID ${2}), blocking the proxy. Stop the local server or run taskkill /F /PID ${3} and retry.",
				Fr: "Le port local 443 est occupé par le serveur local ${1} (PID ${2}), bloquant le proxy. Arrêtez-le ou exécutez taskkill /F /PID ${3} et réessayez.",
				Ru: "Локальный порт 443 занят локальным сервером ${1} (PID ${2}); прокси не может запуститься. Остановите сервер или выполните taskkill /F /PID ${3} и повторите.",
				Pt: "A porta local 443 está ocupada pelo servidor local ${1} (PID ${2}) e bloqueia o proxy. Pare o servidor local ou rode taskkill /F /PID ${3} e tente de novo.",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 当前被 (.*) \(PID ([0-9]+)\) 占用，并非服务端 gateway\.exe；请先杀掉该进程（taskkill /F /PID ([0-9]+)）后再启动服务端重试$`),
			text: translation{
				En: "${1} is occupied by ${2} (PID ${3}) instead of gateway.exe. Kill it (taskkill /F /PID ${4}), then start the server and retry.",
				Fr: "${1} est occupé par ${2} (PID ${3}) au lieu de gateway.exe. Terminez ce processus (taskkill /F /PID ${4}) puis relancez le serveur.",
				Ru: "Адрес ${1} занят процессом ${2} (PID ${3}), а не gateway.exe. Завершите процесс (taskkill /F /PID ${4}) и запустите сервер снова.",
				Pt: "${1} está ocupada por ${2} (PID ${3}) em vez de gateway.exe. Encerre (taskkill /F /PID ${4}), inicie o servidor e tente de novo.",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 当前被系统进程 System \(PID 4，常见为 IIS/HTTP\.sys\) 占用，并非服务端 gateway\.exe；请先停止相关系统服务后再启动服务端重试$`),
			text: translation{
				En: "${1} is occupied by System (PID 4, often IIS/HTTP.sys) instead of gateway.exe. Stop that system service, then start the server and retry.",
				Fr: "${1} est occupé par System (PID 4, souvent IIS/HTTP.sys) au lieu de gateway.exe. Arrêtez ce service puis relancez le serveur.",
				Ru: "Адрес ${1} занят системным процессом System (PID 4, обычно IIS/HTTP.sys), а не gateway.exe. Остановите службу и запустите сервер снова.",
				Pt: "${1} está ocupada pelo System (PID 4, muitas vezes IIS/HTTP.sys) em vez de gateway.exe. Pare esse serviço, inicie o servidor e tente de novo.",
			},
		},
		// ---- 新增：服务端管理、登录错误、自动识别、诊断/修复与贡献者页动态文案 ----
		{
			pattern: regexp.MustCompile(`^已自动识别游戏目录：(.*)$`),
			text: translation{
				En: "Detected game directory: ${1}",
				Fr: "Dossier du jeu détecté : ${1}",
				Ru: "Папка игры найдена: ${1}",
				Pt: "Pasta do jogo detectada: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^登录成功，证书已安装并保存令牌；请主动点击「启动游戏加入服务器」(.*)$`),
			text: translation{
				En: "Signed in. The certificate was installed and the token saved. Click Start game and join when ready.${1}",
				Fr: "Connexion réussie. Le certificat a été installé et le jeton enregistré. Cliquez sur Lancer le jeu et rejoindre.${1}",
				Ru: "Вход выполнен. Сертификат установлен, токен сохранён. Нажмите «Запустить игру и войти».${1}",
				Pt: "Conectado. O certificado foi instalado e o token salvo. Clique em Iniciar o jogo e entrar quando estiver pronto.${1}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Signed in. The certificate was installed and the token saved. Click Start game and join when ready.${1}",
					Fr: "Connexion réussie. Le certificat a été installé et le jeton enregistré. Cliquez sur Lancer le jeu et rejoindre.${1}",
					Ru: "Вход выполнен. Сертификат установлен, токен сохранён. Нажмите «Запустить игру и войти».${1}",
					Pt: "Conectado. O certificado foi instalado e o token salvo. Clique em Iniciar o jogo e entrar quando estiver pronto.${1}",
				}.forLanguage(lang, match[0])
				extra := strings.TrimPrefix(strings.TrimSpace(match[1]), "。")
				if extra != "" {
					extra = " " + Text(lang, extra)
				}
				return strings.ReplaceAll(t, "${1}", extra)
			},
		},
		{
			pattern: regexp.MustCompile(`^登录成功，但令牌缓存保存失败，本次运行仍可使用: (.*)$`),
			text: translation{
				En: "Signed in, though saving the session cache failed (usable for this run): ${1}",
				Fr: "Connexion réussie, mais échec de la sauvegarde du cache de session (valide pour cette session) : ${1}",
				Ru: "Вход выполнен, но не удалось сохранить кэш сеанса (доступно для текущего запуска): ${1}",
				Pt: "Conectado, mas falhou ao salvar o cache da sessão (vale só nesta execução): ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^无法连接登录接口: (.*)$`),
			text: translation{
				En: "Cannot connect to sign-in endpoint: ${1}",
				Fr: "Impossible de joindre le point de connexion : ${1}",
				Ru: "Не удалось подключиться к точке входа: ${1}",
				Pt: "Não foi possível conectar ao endereço de login: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^证书不可信或服务器地址不匹配: (.*)$`),
			text: translation{
				En: "Untrusted certificate or server hostname mismatch: ${1}",
				Fr: "Certificat non approuvé ou adresse du serveur incompatible : ${1}",
				Ru: "Недоверенный сертификат или несовпадение адреса сервера: ${1}",
				Pt: "Certificado não confiável ou nome do servidor não confere: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^安装服务器证书失败: (.*)$`),
			text: translation{
				En: "Failed to install server certificate: ${1}",
				Fr: "Échec de l’installation du certificat serveur : ${1}",
				Ru: "Не удалось установить сертификат сервера: ${1}",
				Pt: "Falha ao instalar o certificado do servidor: ${1}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Failed to install server certificate: ${1}",
					Fr: "Échec de l’installation du certificat serveur : ${1}",
					Ru: "Не удалось установить сертификат сервера: ${1}",
					Pt: "Falha ao instalar o certificado do servidor: ${1}",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
			},
		},
		{
			pattern: regexp.MustCompile(`^账号或密码错误: (.*)$`),
			text: translation{
				En: "Incorrect account or password: ${1}",
				Fr: "Compte ou mot de passe incorrect : ${1}",
				Ru: "Неверный аккаунт или пароль: ${1}",
				Pt: "Conta ou senha incorreta: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^登录接口返回 HTTP ([0-9]+)(.*)$`),
			text: translation{
				En: "Sign-in endpoint returned HTTP ${1}${2}",
				Fr: "Le serveur de connexion a renvoyé HTTP ${1}${2}",
				Ru: "Сервер входа вернул HTTP ${1}${2}",
				Pt: "O endereço de login retornou HTTP ${1}${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^服务器地址无效: (.*)$`),
			text: translation{
				En: "Invalid server address: ${1}",
				Fr: "Adresse serveur invalide : ${1}",
				Ru: "Недопустимый адрес сервера: ${1}",
				Pt: "Endereço de servidor inválido: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^远程配置获取失败: (.*)$`),
			text: translation{
				En: "Failed to fetch remote configuration: ${1}",
				Fr: "Échec de récupération de la configuration distante : ${1}",
				Ru: "Не удалось загрузить удалённую конфигурацию: ${1}",
				Pt: "Falha ao buscar a configuração remota: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^远程配置验证失败: (.*)$`),
			text: translation{
				En: "Remote configuration verification failed: ${1}",
				Fr: "Échec de validation de la configuration distante : ${1}",
				Ru: "Ошибка проверки удалённой конфигурации: ${1}",
				Pt: "Falha na verificação da configuração remota: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*)，请重新登录$`),
			text: translation{
				En: "${1}. Please sign in again.",
				Fr: "${1}. Veuillez vous reconnecter.",
				Ru: "${1}. Войдите снова.",
				Pt: "${1}. Entre de novo.",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "${1}. Please sign in again.",
					Fr: "${1}. Veuillez vous reconnecter.",
					Ru: "${1}. Войдите снова.",
					Pt: "${1}. Entre de novo.",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
			},
		},
		{
			pattern: regexp.MustCompile(`^缺少 (.*)：请从 RF4 Hub 检查本地服务包，加入朋友无需开服$`),
			text: translation{
				En: "Missing ${1}. Check the local server package in RF4 Hub. Guests do not need a server.",
				Fr: "Fichier manquant (${1}). Vérifiez le serveur local dans RF4 Hub. Les invités n’ont pas besoin de serveur.",
				Ru: "Отсутствует ${1}. Проверьте локальный сервер в RF4 Hub. Гостям сервер не нужен.",
				Pt: "Falta ${1}. Confira o pacote do servidor local no RF4 Hub. Convidados não precisam de servidor.",
			},
		},
		{
			pattern: regexp.MustCompile(`^目录：(.*) · 配置：(.*)$`),
			text: translation{
				En: "Dir: ${1} · Config: ${2}",
				Fr: "Dossier : ${1} · Config : ${2}",
				Ru: "Папка: ${1} · Конфиг: ${2}",
				Pt: "Pasta: ${1} · Config: ${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^配置：(.*) · 程序目录：(.*)$`),
			text: translation{
				En: "Config: ${1} · Binaries: ${2}",
				Fr: "Config : ${1} · Binaires : ${2}",
				Ru: "Конфиг: ${1} · Каталог: ${2}",
				Pt: "Config: ${1} · Binários: ${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^登录 (.*) · 实时 (.*)$`),
			text: translation{
				En: "Login ${1} · Realtime ${2}",
				Fr: "Connexion ${1} · Temps réel ${2}",
				Ru: "Вход ${1} · Реалтайм ${2}",
				Pt: "Login ${1} · Tempo real ${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^正在启动 (.*)\.exe…$`),
			text: translation{
				En: "Starting ${1}.exe…",
				Fr: "Démarrage de ${1}.exe…",
				Ru: "Запуск ${1}.exe…",
				Pt: "Iniciando ${1}.exe…",
			},
		},
		{
			pattern: regexp.MustCompile(`^正在停止 (.*)\.exe…$`),
			text: translation{
				En: "Stopping ${1}.exe…",
				Fr: "Arrêt de ${1}.exe…",
				Ru: "Остановка ${1}.exe…",
				Pt: "Parando ${1}.exe…",
			},
		},
		{
			pattern: regexp.MustCompile(`^正在重启 (.*)\.exe…$`),
			text: translation{
				En: "Restarting ${1}.exe…",
				Fr: "Redémarrage de ${1}.exe…",
				Ru: "Перезапуск ${1}.exe…",
				Pt: "Reiniciando ${1}.exe…",
			},
		},
		{
			pattern: regexp.MustCompile(`^正在执行 (.*) \((.*)\)…$`),
			text: translation{
				En: "Running ${1} (${2})…",
				Fr: "Exécution de ${1} (${2})…",
				Ru: "Выполнение ${1} (${2})…",
				Pt: "Executando ${1} (${2})…",
			},
		},
		{
			pattern: regexp.MustCompile(`^seed\.exe 初始化失败: (.*)$`),
			text: translation{
				En: "seed.exe initialization failed: ${1}",
				Fr: "Échec de l’initialisation de seed.exe : ${1}",
				Ru: "Ошибка инициализации seed.exe: ${1}",
				Pt: "Falha na inicialização do seed.exe: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^启动服务器组件失败: (.*)$`),
			text: translation{
				En: "Failed to start server components: ${1}",
				Fr: "Échec du démarrage des composants serveur : ${1}",
				Ru: "Не удалось запустить компоненты сервера: ${1}",
				Pt: "Falha ao iniciar os componentes do servidor: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^服务器组件异常: (.*)$`),
			text: translation{
				En: "Server component error: ${1}",
				Fr: "Erreur du composant serveur : ${1}",
				Ru: "Ошибка компонента сервера: ${1}",
				Pt: "Erro em componente do servidor: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^找不到 config\.yaml，无法启动 (.*)$`),
			text: translation{
				En: "config.yaml not found; cannot start ${1}",
				Fr: "config.yaml introuvable ; impossible de démarrer ${1}",
				Ru: "Файл config.yaml не найден; не удаётся запустить ${1}",
				Pt: "config.yaml não encontrado; não dá para iniciar ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^找不到 (.*)$`),
			text: translation{
				En: "Not found: ${1}",
				Fr: "Introuvable : ${1}",
				Ru: "Не найден: ${1}",
				Pt: "Não encontrado: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^停止外部进程 (.*) \(PID ([0-9]+)\) 失败: (.*)$`),
			text: translation{
				En: "Failed to stop external process ${1} (PID ${2}): ${3}",
				Fr: "Échec de l’arrêt du processus externe ${1} (PID ${2}) : ${3}",
				Ru: "Не удалось остановить внешний процесс ${1} (PID ${2}): ${3}",
				Pt: "Falha ao parar o processo externo ${1} (PID ${2}): ${3}",
			},
		},
		{
			pattern: regexp.MustCompile(`^停止 (.*) \(PID ([0-9]+)\) 失败: (.*)$`),
			text: translation{
				En: "Failed to stop ${1} (PID ${2}): ${3}",
				Fr: "Échec de l’arrêt de ${1} (PID ${2}) : ${3}",
				Ru: "Не удалось остановить ${1} (PID ${2}): ${3}",
				Pt: "Falha ao parar ${1} (PID ${2}): ${3}",
			},
		},
		{
			pattern: regexp.MustCompile(`^停止 (.*) 失败: (.*)$`),
			text: translation{
				En: "Failed to stop ${1}: ${2}",
				Fr: "Échec de l’arrêt de ${1} : ${2}",
				Ru: "Не удалось остановить ${1}: ${2}",
				Pt: "Falha ao parar ${1}: ${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^已停止 (.*) \(PID ([0-9]+)\)$`),
			text: translation{
				En: "Stopped ${1} (PID ${2})",
				Fr: "${1} arrêté (PID ${2})",
				Ru: "${1} остановлен (PID ${2})",
				Pt: "${1} parado (PID ${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^已停止 (.*)$`),
			text: translation{
				En: "Stopped ${1}",
				Fr: "${1} arrêté",
				Ru: "${1} остановлен",
				Pt: "${1} parado",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 当前未运行$`),
			text: translation{
				En: "${1} is not currently running",
				Fr: "${1} ne fonctionne pas actuellement",
				Ru: "${1} сейчас не запущен",
				Pt: "${1} não está em execução",
			},
		},
		{
			pattern: regexp.MustCompile(`^重启 (.*)\.exe 失败: (.*)$`),
			text: translation{
				En: "Failed to restart ${1}.exe: ${2}",
				Fr: "Échec du redémarrage de ${1}.exe : ${2}",
				Ru: "Не удалось перезапустить ${1}.exe: ${2}",
				Pt: "Falha ao reiniciar ${1}.exe: ${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^已重启 (.*)\.exe$`),
			text: translation{
				En: "Restarted ${1}.exe",
				Fr: "${1}.exe redémarré",
				Ru: "${1}.exe перезапущен",
				Pt: "${1}.exe reiniciado",
			},
		},
		{
			pattern: regexp.MustCompile(`^停止旧进程 (.*)\.exe \(PID ([0-9]+)\) 失败: (.*)$`),
			text: translation{
				En: "Failed to stop previous ${1}.exe (PID ${2}): ${3}",
				Fr: "Échec de l’arrêt de l’ancien processus ${1}.exe (PID ${2}) : ${3}",
				Ru: "Не удалось остановить прежний ${1}.exe (PID ${2}): ${3}",
				Pt: "Falha ao parar o ${1}.exe anterior (PID ${2}): ${3}",
			},
		},
		{
			pattern: regexp.MustCompile(`^启动 (.*) 失败: (.*)$`),
			text: translation{
				En: "Failed to start ${1}: ${2}",
				Fr: "Échec du démarrage de ${1} : ${2}",
				Ru: "Не удалось запустить ${1}: ${2}",
				Pt: "Falha ao iniciar ${1}: ${2}",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 启动失败，请查看 logs/(.*)\.log$`),
			text: translation{
				En: "${1} failed to start; check logs/${2}.log",
				Fr: "Échec du démarrage de ${1} ; consultez logs/${2}.log",
				Ru: "Не удалось запустить ${1}; проверьте logs/${2}.log",
				Pt: "${1} falhou ao iniciar; veja logs/${2}.log",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 已启动 \(PID ([0-9]+)\)$`),
			text: translation{
				En: "${1} started (PID ${2})",
				Fr: "${1} démarré (PID ${2})",
				Ru: "${1} запущен (PID ${2})",
				Pt: "${1} iniciado (PID ${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 已在后台运行 \(PID ([0-9]+)\)$`),
			text: translation{
				En: "${1} is already running in background (PID ${2})",
				Fr: "${1} fonctionne déjà en arrière-plan (PID ${2})",
				Ru: "${1} уже работает в фоновом режиме (PID ${2})",
				Pt: "${1} já está em execução em segundo plano (PID ${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 已在运行中$`),
			text: translation{
				En: "${1} is already running",
				Fr: "${1} fonctionne déjà",
				Ru: "${1} уже запущен",
				Pt: "${1} já está em execução",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 正在启动中$`),
			text: translation{
				En: "${1} is starting…",
				Fr: "${1} est en cours de démarrage…",
				Ru: "${1} запускается…",
				Pt: "${1} está iniciando…",
			},
		},
		{
			pattern: regexp.MustCompile(`^launcher\.exe 已在运行 \(PID ([0-9]+) · (.*)\)$`),
			text: translation{
				En: "launcher.exe is already running (PID ${1} · ${2})",
				Fr: "launcher.exe fonctionne déjà (PID ${1} · ${2})",
				Ru: "launcher.exe уже запущен (PID ${1} · ${2})",
				Pt: "launcher.exe já está em execução (PID ${1} · ${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^已启动本地控制中心 launcher\.exe \(PID ([0-9]+) · (.*)\)$`),
			text: translation{
				En: "Started local control center launcher.exe (PID ${1} · ${2})",
				Fr: "Centre de contrôle local launcher.exe démarré (PID ${1} · ${2})",
				Ru: "Локальный центр управления launcher.exe запущен (PID ${1} · ${2})",
				Pt: "Central de controle local launcher.exe iniciada (PID ${1} · ${2})",
			},
		},
		{
			pattern: regexp.MustCompile(`^未知服务端组件: (.*)$`),
			text: translation{
				En: "Unknown server component: ${1}",
				Fr: "Composant serveur inconnu : ${1}",
				Ru: "Неизвестный компонент сервера: ${1}",
				Pt: "Componente de servidor desconhecido: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^该组件不支持单独重启: (.*)$`),
			text: translation{
				En: "Component cannot be restarted individually: ${1}",
				Fr: "Ce composant ne peut pas être redémarré séparément : ${1}",
				Ru: "Этот компонент нельзя перезапустить отдельно: ${1}",
				Pt: "Este componente não pode ser reiniciado sozinho: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^1\. 本机 config\.yaml 当前配置单账号：(.*)，密码仍为默认 player123（来自 gateway\.login_password）。$`),
			text: translation{
				En: "1. Local config.yaml configured single account: ${1} with default password player123 (from gateway.login_password).",
				Fr: "1. Compte unique config.yaml local : ${1}, mot de passe par défaut player123 (gateway.login_password).",
				Ru: "1. Локальный config.yaml настроен на аккаунт: ${1}, пароль по умолчанию player123 (из gateway.login_password).",
				Pt: "1. O config.yaml local configurou a conta única ${1} com a senha padrão player123 (de gateway.login_password).",
			},
		},
		{
			pattern: regexp.MustCompile(`^1\. 本机 config\.yaml 当前配置单账号：(.*)，密码已自定义（以本机 config\.yaml 为准）。$`),
			text: translation{
				En: "1. Local config.yaml configured single account: ${1} with a custom password (see local config.yaml).",
				Fr: "1. Compte unique config.yaml local : ${1}, mot de passe personnalisé (voir config.yaml).",
				Ru: "1. Локальный config.yaml настроен на аккаунт: ${1}, пароль изменён (см. config.yaml).",
				Pt: "1. O config.yaml local configurou a conta única ${1} com senha personalizada (veja o config.yaml local).",
			},
		},
		{
			pattern: regexp.MustCompile(`^1\. 管理后台账号（(.*)，密码见 config\.yaml 的 admin\.password）保存在 admin_user 表，仅用于登录管理后台（(.*) 或控制中心 /admin/）。$`),
			text: translation{
				En: "1. Admin account (${1}; password in config.yaml admin.password) is stored in admin_user and works only for the Admin Console (${2} or /admin/).",
				Fr: "1. Le compte admin (${1}, mot de passe dans config.yaml admin.password) est stocké dans admin_user et sert uniquement à la console d’administration (${2} ou /admin/).",
				Ru: "1. Учётная запись админ-панели (${1}, пароль в config.yaml admin.password) хранится в admin_user и подходит только для админ-панели (${2} или /admin/).",
				Pt: "1. A conta admin (${1}; senha em config.yaml admin.password) fica em admin_user e vale só para o painel (${2} ou /admin/).",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机默认配置账号 (.*) / player123（见 config\.yaml 的 gateway 段）；多账号请在管理后台「玩家账号」页创建$`),
			text: translation{
				En: "Default local config account: ${1} / player123 (from config.yaml gateway section); create additional player accounts in Admin Console.",
				Fr: "Compte local par défaut : ${1} / player123 (section gateway de config.yaml) ; créez d’autres comptes dans la console admin.",
				Ru: "Локальный аккаунт по умолчанию: ${1} / player123 (раздел gateway в config.yaml); дополнительные аккаунты создаются в админ-панели.",
				Pt: "Conta padrão do config local: ${1} / player123 (seção gateway do config.yaml); crie outras contas de jogador no painel admin.",
			},
		},
		{
			pattern: regexp.MustCompile(`^本机配置账号 (.*)（密码见 config\.yaml 的 gateway\.login_password）；多账号请在管理后台「玩家账号」页创建$`),
			text: translation{
				En: "Local config account: ${1} (password in config.yaml gateway.login_password); create additional player accounts in Admin Console.",
				Fr: "Compte local configuré : ${1} (mot de passe dans gateway.login_password) ; créez d’autres comptes dans la console admin.",
				Ru: "Локальный аккаунт: ${1} (пароль в config.yaml gateway.login_password); дополнительные аккаунты создаются в админ-панели.",
				Pt: "Conta do config local: ${1} (senha em config.yaml gateway.login_password); crie outras contas de jogador no painel admin.",
			},
		},
		{
			pattern: regexp.MustCompile(`^启动器日志：(.*)$`),
			text: translation{
				En: "Launcher log: ${1}",
				Fr: "Journal du lanceur : ${1}",
				Ru: "Журнал лаунчера: ${1}",
				Pt: "Log do inicializador: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^api\.rf4game\.ru / \.com → (.*)$`),
			text: translation{
				En: "api.rf4game.ru / .com → ${1}",
				Fr: "api.rf4game.ru / .com → ${1}",
				Ru: "api.rf4game.ru / .com → ${1}",
				Pt: "api.rf4game.ru / .com → ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^缺少 (api\.rf4game\.(?:ru|com))$`),
			text: translation{
				En: "Missing ${1}",
				Fr: "${1} manquant",
				Ru: "Отсутствует ${1}",
				Pt: "Falta ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 存在 ([0-9]+) 条重复映射（(.*)）$`),
			text: translation{
				En: "${1} has ${2} duplicate mappings (${3})",
				Fr: "${1} possède ${2} entrées en double (${3})",
				Ru: "Для ${1} найдено ${2} дублирующих записей (${3})",
				Pt: "${1} tem ${2} mapeamentos duplicados (${3})",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*) 指向 (.*)，应为 (.*)$`),
			text: translation{
				En: "${1} points to ${2}, expected ${3}",
				Fr: "${1} pointe vers ${2}, attendu ${3}",
				Ru: "${1} указывает на ${2}, ожидается ${3}",
				Pt: "${1} aponta para ${2}, o esperado é ${3}",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*)（应指向 (.*)）$`),
			text: translation{
				En: "${1} (should point to ${2})",
				Fr: "${1} (doit pointer vers ${2})",
				Ru: "${1} (должен указывать на ${2})",
				Pt: "${1} (deveria apontar para ${2})",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "${1} (should point to ${2})",
					Fr: "${1} (doit pointer vers ${2})",
					Ru: "${1} (должен указывать на ${2})",
					Pt: "${1} (deveria apontar para ${2})",
				}.forLanguage(lang, match[0])
				t = strings.ReplaceAll(t, "${1}", translateJoinedList(lang, match[1], "；", "; "))
				return strings.ReplaceAll(t, "${2}", match[2])
			},
		},
		{
			pattern: regexp.MustCompile(`^恢复 hosts 需要管理员权限: (.*)$`),
			text: translation{
				En: "Administrator permission is required to restore Hosts: ${1}",
				Fr: "Les droits administrateur sont requis pour restaurer Hosts : ${1}",
				Ru: "Для восстановления Hosts требуются права администратора: ${1}",
				Pt: "É preciso permissão de administrador para restaurar o Hosts: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^保存游戏目录失败: (.*)$`),
			text: translation{
				En: "Failed to save game directory: ${1}",
				Fr: "Échec de l’enregistrement du dossier du jeu : ${1}",
				Ru: "Не удалось сохранить папку игры: ${1}",
				Pt: "Falha ao salvar a pasta do jogo: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^准备 HTTPS 证书失败: (.*)$`),
			text: translation{
				En: "Failed to prepare HTTPS certificate: ${1}",
				Fr: "Échec de préparation du certificat HTTPS : ${1}",
				Ru: "Не удалось подготовить сертификат HTTPS: ${1}",
				Pt: "Falha ao preparar o certificado HTTPS: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^安装 HTTPS 证书失败: (.*)$`),
			text: translation{
				En: "Failed to install HTTPS certificate: ${1}",
				Fr: "Échec de l’installation du certificat HTTPS : ${1}",
				Ru: "Не удалось установить сертификат HTTPS: ${1}",
				Pt: "Falha ao instalar o certificado HTTPS: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^修改 Hosts 失败: (.*)$`),
			text: translation{
				En: "Failed to update Hosts: ${1}",
				Fr: "Échec de modification de Hosts : ${1}",
				Ru: "Не удалось изменить Hosts: ${1}",
				Pt: "Falha ao atualizar o Hosts: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^Hosts 写入校验未通过: (.*)$`),
			text: translation{
				En: "Hosts write verification failed: ${1}",
				Fr: "Échec de vérification de l’écriture de Hosts : ${1}",
				Ru: "Проверка записи Hosts не пройдена: ${1}",
				Pt: "Falha ao verificar a gravação do Hosts: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^还原 GameAssembly\.dll 失败: (.*)$`),
			text: translation{
				En: "Failed to restore GameAssembly.dll: ${1}",
				Fr: "Échec de restauration de GameAssembly.dll : ${1}",
				Ru: "Не удалось восстановить GameAssembly.dll: ${1}",
				Pt: "Falha ao restaurar GameAssembly.dll: ${1}",
			},
		},
		{
			pattern: regexp.MustCompile(`^共 ([0-9]+) 位 · (.*)$`),
			text: translation{
				En: "${1} contributors · ${2}",
				Fr: "${1} contributeurs · ${2}",
				Ru: "${1} участников · ${2}",
				Pt: "${1} colaboradores · ${2}",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "${1} contributors · ${2}",
					Fr: "${1} contributeurs · ${2}",
					Ru: "${1} участников · ${2}",
					Pt: "${1} colaboradores · ${2}",
				}.forLanguage(lang, match[0])
				t = strings.ReplaceAll(t, "${1}", match[1])
				return strings.ReplaceAll(t, "${2}", Text(lang, match[2]))
			},
		},
		{
			pattern: regexp.MustCompile(`^自定义端口 ([0-9]+)：启动游戏时将自动启用本机 443 代理转发；密码不落盘。$`),
			text: translation{
				En: "Custom port ${1}: local 443 proxy forwarding will start automatically when launching. Password is not saved.",
				Fr: "Port personnalisé ${1} : le relais local 443 démarrera automatiquement au lancement. Mot de passe non enregistré.",
				Ru: "Порт ${1}: локальный прокси 443 запустится автоматически при старте игры. Пароль не сохраняется.",
				Pt: "Porta personalizada ${1}: o encaminhamento do proxy local 443 inicia sozinho ao abrir o jogo. A senha não é salva.",
			},
		},
		{
			pattern: regexp.MustCompile(`^已识别虚拟局域网段: (.*)（([^）]+)）$`),
			text: translation{
				En: "Virtual LAN subnet detected: ${1} (${2})",
				Fr: "Sous-réseau LAN virtuel détecté : ${1} (${2})",
				Ru: "Обнаружена подсеть виртуальной ЛВС: ${1} (${2})",
				Pt: "Sub-rede de LAN virtual detectada: ${1} (${2})",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "Virtual LAN subnet detected: ${1} (${2})",
					Fr: "Sous-réseau LAN virtuel détecté : ${1} (${2})",
					Ru: "Обнаружена подсеть виртуальной ЛВС: ${1} (${2})",
					Pt: "Sub-rede de LAN virtual detectada: ${1} (${2})",
				}.forLanguage(lang, match[0])
				t = strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
				return strings.ReplaceAll(t, "${2}", match[2])
			},
		},
		{
			pattern: regexp.MustCompile(`^目标使用自定义端口 ([0-9]+)，启动游戏时将自动启用本机 443 代理转发至 (.*)$`),
			text: translation{
				En: "Target uses custom port ${1}; local 443 proxy will forward to ${2} on launch.",
				Fr: "La cible utilise le port personnalisé ${1} ; le proxy local 443 redirigera vers ${2} au lancement.",
				Ru: "Цель использует порт ${1}; при запуске локальный прокси 443 перенаправит на ${2}.",
				Pt: "O destino usa a porta personalizada ${1}; o proxy local 443 encaminha para ${2} ao iniciar.",
			},
		},
		{
			pattern: regexp.MustCompile(`^(.*)（本机未检测到服务端程序：单机请使用完整服务端包，联机请切到顶部「局域网」并填房主 IP）$`),
			text: translation{
				En: "${1} (No local server found: use the full server package for solo play, or switch to LAN above and enter the host IP.)",
				Fr: "${1} (Aucun serveur local détecté : utilisez le pack serveur complet en solo, ou passez en LAN ci-dessus avec l’IP de l’hôte.)",
				Ru: "${1} (Локальный сервер не найден: для одиночной игры используйте полную сборку сервера, для сети выберите режим ЛВС сверху и укажите IP хоста.)",
				Pt: "${1} (Nenhum servidor local encontrado: use o pacote completo para jogar solo, ou mude para LAN acima e informe o IP do anfitrião.)",
			},
			post: func(lang string, match []string) string {
				t := translation{
					En: "${1} (No local server found: use the full server package for solo play, or switch to LAN above and enter the host IP.)",
					Fr: "${1} (Aucun serveur local détecté : utilisez le pack serveur complet en solo, ou passez en LAN ci-dessus avec l’IP de l’hôte.)",
					Ru: "${1} (Локальный сервер не найден: для одиночной игры используйте полную сборку сервера, для сети выберите режим ЛВС сверху и укажите IP хоста.)",
					Pt: "${1} (Nenhum servidor local encontrado: use o pacote completo para jogar solo, ou mude para LAN acima e informe o IP do anfitrião.)",
				}.forLanguage(lang, match[0])
				return strings.ReplaceAll(t, "${1}", Text(lang, match[1]))
			},
		},
	}
}
