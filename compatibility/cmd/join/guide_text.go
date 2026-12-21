//go:build windows

package main

type guidePage struct{ title, body string }

type guideText struct {
	name, skip, back, next, done string
	pages                        [guideTotal]guidePage
	locked                       guidePage
}

func guideStrings() *guideText {
	if s := guideTranslations[currentJoinLanguage()]; s != nil {
		return s
	}
	return guideTranslations["zh"]
}

var guideTranslations = map[string]*guideText{
	"zh": {
		name: "使用指引", skip: "跳过", back: "上一步", next: "下一步", done: "完成",
		pages: [guideTotal]guidePage{
			{"单机还是联机？", "单机请从 RF4 Hub 点击「启动游戏」。当房主请先在纯净环境开启局域网服务。\n加入朋友时，回到 Hub 粘贴房主邀请，无需开服。"},
			{"确认服务器地址", "本地游玩保留默认地址 127.0.0.1 和端口。\n加入朋友的房间，填写房主提供的局域网 IP 和端口，例如 192.168.1.20:443。地址已锁定时只需核对。"},
			{"用玩家账号登录", "单机请打开服务端的 config.yaml，在 gateway 下查看 login_account 和 login_password。\n联机请向房主索取玩家账号和密码。\nadmin 只能登录管理后台，不能进游戏。"},
			{"找到游戏本体", "先看自动识别的目录是否正确。若为空或有误，点「浏览…」，在 RF4 安装目录中选择 rf4_x64.exe。\nRF4 Hub 压缩包不含游戏本体。"},
			{"登录并启动游戏", "填好地址、账号、密码和游戏目录后，点右上角的启动按钮。\n游戏期间可以最小化 RF4 Hub，但请勿关闭窗口，以免连接中断。"},
			{"连不上时从这里检查", "遇到问题，先打开「连接诊断」查看原因。要回官方服，先退出游戏，再用「还原官方配置」。\n启动台右下角可随时重看本指引。"},
		},
		locked: guidePage{"确认连接方式", "启动参数已指定服务器，RF4 Hub 会自动选择本地或局域网。你无需切换模式或修改地址。"},
	},
	"en": {
		name: "Quick guide", skip: "Skip", back: "Back", next: "Next", done: "Done",
		pages: [guideTotal]guidePage{
			{"Choose a connection", "Start solo play from RF4 Hub. To host, enable LAN in a clean environment first. Guests can paste an invitation in the Hub without running a server."},
			{"Check the server address", "Keep 127.0.0.1 for local play. To join a friend, enter the host’s LAN address and port, e.g. 192.168.1.20:443. If the address is locked, just check it."},
			{"Use a player account", "For local play, see the gateway section of the server’s config.yaml. On LAN, ask the host for a player login and password. The admin account is for the dashboard only."},
			{"Locate the game", "Check the detected folder. If it’s empty or incorrect, click Browse… and select rf4_x64.exe in your RF4 installation. The RF4 Hub package does not include the game."},
			{"Sign in and play", "Fill in the address, player login, password and game folder, then click the launch button at the top right. Keep RF4 Hub open while playing to stay connected. You can minimize it."},
			{"Troubleshoot a connection", "Open Diagnostics to check for problems. To return to official servers, exit the game and use Restore Official. You can reopen this guide at the bottom right of the launch screen."},
		},
		locked: guidePage{"Check the connection", "Launch options specify the server. RF4 Hub selects Local or LAN automatically. You can leave the mode and address as they are."},
	},
	"fr": {
		name: "Guide rapide", skip: "Passer", back: "Précédent", next: "Suivant", done: "Terminer",
		pages: [guideTotal]guidePage{
			{"Choisir la connexion", "Lancez le jeu solo depuis RF4 Hub. Pour héberger, activez le réseau local dans un environnement sans mods. Pour rejoindre un ami, collez son invitation dans le Hub."},
			{"Vérifier l’adresse du serveur", "En local, gardez 127.0.0.1. Pour rejoindre un ami, entrez son IP locale et le port, par exemple 192.168.1.20:443. Si l’adresse est verrouillée, vérifiez-la simplement."},
			{"Utiliser un compte joueur", "En local, consultez la section gateway du fichier config.yaml du serveur. En LAN, demandez vos identifiants à l’hôte. Le compte admin est réservé à l’administration."},
			{"Trouver le jeu", "Vérifiez le dossier détecté. S’il est vide ou incorrect, cliquez sur Parcourir… et choisissez rf4_x64.exe dans le dossier de RF4. Le jeu est fourni séparément."},
			{"Se connecter et jouer", "Indiquez l’adresse, le compte, le mot de passe et le dossier du jeu. Cliquez sur le bouton de lancement en haut à droite. Gardez RF4 Hub ouvert pendant la partie. Vous pouvez le réduire."},
			{"Résoudre un problème de connexion", "Ouvrez Diagnostic en cas de problème. Pour revenir aux serveurs officiels, quittez le jeu et cliquez sur Rétablir l’officiel. Retrouvez ce guide en bas à droite de l’écran de lancement."},
		},
		locked: guidePage{"Vérifier la connexion", "Les options de lancement imposent le serveur. RF4 Hub choisit automatiquement Local ou LAN. Laissez le mode et l’adresse tels quels."},
	},
	"ru": {
		name: "Как играть", skip: "Пропустить", back: "Назад", next: "Далее", done: "Готово",
		pages: [guideTotal]guidePage{
			{"Выберите режим", "Запускайте одиночную игру из RF4 Hub. Для своего сервера включите LAN в среде без модов. Чтобы играть у друга, вставьте его приглашение в Hub."},
			{"Проверьте адрес сервера", "Для локальной игры оставьте 127.0.0.1. Для игры у друга укажите его локальный IP и порт, например 192.168.1.20:443. Если адрес заблокирован, просто проверьте его."},
			{"Войдите как игрок", "Локальный логин и пароль указаны в разделе gateway файла config.yaml сервера. Для LAN запросите их у хоста. Учётная запись admin нужна только для панели управления."},
			{"Укажите папку игры", "Проверьте найденную папку. Если поле пусто или путь неверный, нажмите «Обзор…» и выберите rf4_x64.exe в папке RF4. Сама игра в пакет RF4 Hub не входит."},
			{"Запустите игру", "Укажите адрес, логин, пароль и папку игры. Нажмите кнопку запуска вверху справа. Для сохранения соединения оставьте RF4 Hub открытым. Окно можно свернуть."},
			{"Если не удалось подключиться", "Откройте «Диагностика». Для возврата на официальные серверы выйдите из игры и выберите «Сброс настроек». Это руководство доступно внизу справа на экране запуска."},
		},
		locked: guidePage{"Проверьте режим", "Сервер задан параметрами запуска. RF4 Hub автоматически выбирает «Локально» или LAN. Менять режим и адрес не нужно."},
	},
	"pt": {
		name: "Guia rápido", skip: "Pular", back: "Voltar", next: "Avançar", done: "Concluir",
		pages: [guideTotal]guidePage{
			{"Escolha a conexão", "No modo solo, inicie o jogo pelo RF4 Hub. Para hospedar, ative a LAN em um ambiente limpo. Convidados colam o convite no Hub sem abrir um servidor."},
			{"Confira o endereço do servidor", "No jogo local, mantenha 127.0.0.1. Para entrar com um amigo, informe o IP e a porta da LAN, por exemplo 192.168.1.20:443. Se o endereço estiver bloqueado, apenas confira."},
			{"Use uma conta de jogador", "No jogo local, veja a seção gateway do config.yaml do servidor. Na LAN, peça ao anfitrião o login e a senha de jogador. A conta admin serve só para o painel."},
			{"Localize o jogo", "Confira a pasta detectada. Se estiver vazia ou errada, clique em Procurar… e escolha rf4_x64.exe na instalação do RF4. O pacote do RF4 Hub não inclui o jogo."},
			{"Entre e jogue", "Preencha endereço, conta, senha e pasta do jogo, depois clique no botão de iniciar no canto superior direito. Mantenha o RF4 Hub aberto durante a partida. Você pode minimizá-lo."},
			{"Se a conexão falhar", "Abra o Diagnóstico para ver a causa. Para voltar aos servidores oficiais, saia do jogo e use Restaurar oficial. Este guia fica no canto inferior direito da tela de início."},
		},
		locked: guidePage{"Confira a conexão", "Os parâmetros de início já definem o servidor. O RF4 Hub escolhe Local ou LAN automaticamente. Não é preciso mudar o modo nem o endereço."},
	},
}
