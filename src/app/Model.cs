using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace Rayline
{
    public enum Phase { Off, Starting, Running, Restarting, Stopping }
    /// What goes through the server: everything, the programs that obey the proxy of Windows, or
    /// those that have the address of this one.
    public enum Reach { All, Sites, Chosen }
    public enum Pane { None, Profiles, Details, Help, Ways, Code, Sites, Port, Rename, Remove, Update }

    /// Everything that the window shows, and everything that it can do. It lives on the thread of the
    /// window.
    public sealed class Model
    {
        readonly string home;
        readonly Vault vault;
        readonly SystemProxy proxy;
        readonly Dispatcher window;
        Json settings;

        public event Action Changed;
        /// The window should come to the front, or go.
        public Action OnShow, OnHide, OnQuit;

        public List<Profile> Profiles = new List<Profile>();
        public Profile Current { get; private set; }
        public Phase Phase { get; private set; }
        public Reach Reach { get; private set; }
        public Pane Pane { get; private set; }
        public Pane SitesFrom { get; private set; }
        public Profile Subject { get; private set; }
        public Issue Problem { get; private set; }
        public bool Leaving { get; private set; }
        public bool Importing { get; private set; }
        public bool Renewing { get; private set; }
        public string Notice { get; private set; }
        /// Why the server cannot be reached.
        public Issue Trouble { get; private set; }
        /// Why all traffic does not go through it, or why Windows has not taken the proxy.
        public Issue WayProblem { get; private set; }
        /// Of the tunnel: null, checking, on or waiting.
        public string Tunnel { get; private set; }
        string tunnelWhy;
        public bool WithoutUdp { get; private set; }
        public bool Online { get; private set; }
        public int Restarts { get; private set; }
        int attempt;
        public DateTime Started { get; private set; }
        /// Milliseconds of the last check, 0 while nobody has asked, -1 while it runs.
        public int Answer { get; private set; }
        public bool RequireEch { get; private set; }
        public int? OwnPort { get; private set; }
        /// Another program had the usual port at the start of this run.
        public int Moved { get; private set; }

        CoreRun core;
        BridgeRun bridge;
        TunnelClient tunnel;
        int corePort, port;
        bool proxied;
        /// Every start and stop gets a new number. What belongs to an older one is not heard any more.
        int run;
        bool quitting;

        internal Model(string home, Dispatcher window)
        {
            this.home = home;
            this.window = window;
            vault = new Vault(home, Names.CoreFile);
            proxy = new SystemProxy(home);
            Online = true;
        }
        public void Open()
        {
            // After a hard end Windows still has the proxy of the last run.
            proxy.Release();
            vault.Recover();
            vault.Tidy();
            TidyUpdate();
            foreach (var file in new[] { SettingsFile, SettingsFile + ".old" })
                if (settings == null) try { settings = Json.TryParse(File.ReadAllText(file)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (settings == null || settings.Is != Json.Kind.Object) settings = Json.Object();
            string reach = settings["reach"].AsText;
            Reach = reach == "sites" ? Reach.Sites : reach == "chosen" ? Reach.Chosen : Reach.All;
            RequireEch = settings["ech"].AsBool;
            int own = (int)settings["port"].AsLong();
            OwnPort = Port.IsGood(own) ? own : (int?)null;
            Profiles = vault.All();
            Current = Profiles.FirstOrDefault(p => p.Id == settings["chosen"].AsText) ?? Profiles.FirstOrDefault();
            NetworkChange.NetworkAddressChanged += (s, e) => window.BeginInvoke(new Action(NetworkChanged));
            var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += (s, e) => Second();
            clock.Start();
            Tell();
            // A new build was installed while the proxy was on.
            if (settings["resume"].AsBool)
            {
                Keep("resume", false);
                if (Current != null && EchBlock == null) Start();
            }
            LookForUpdate(false);
        }
        string SettingsFile { get { return Path.Combine(home, "settings.json"); } }
        void Keep(string name, Json value)
        {
            settings[name] = value;
            // In one step, so that a power failure leaves the old ones or the new ones and never a half.
            try
            {
                File.WriteAllText(SettingsFile + ".new", settings.ToString());
                if (File.Exists(SettingsFile)) File.Replace(SettingsFile + ".new", SettingsFile, SettingsFile + ".old"); else File.Move(SettingsFile + ".new", SettingsFile);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        bool told;
        /// Several changes at once are one for the window.
        void Tell()
        {
            if (told) return;
            told = true;
            window.BeginInvoke(DispatcherPriority.Normal, new Action(() => { told = false; if (Changed != null) Changed(); }));
        }
        void Later(int myRun, Action work)
        {
            window.BeginInvoke(new Action(() => { if (myRun == run) { work(); Tell(); } }));
        }

        // MARK: what it is just now

        public bool Free { get { return Phase == Phase.Off && !Importing && !Renewing && !quitting; } }
        public bool Active { get { return Phase == Phase.Running || Phase == Phase.Restarting; } }
        public bool Running { get { return Phase == Phase.Running; } }
        public bool CanToggle { get { return (Free || Active || Phase == Phase.Starting) && Pane == Pane.None && Problem == null && !Leaving; } }
        public Issue EchBlock { get { return RequireEch && Current != null ? Current.EchProblem : null; } }
        /// Where programs of this computer find the proxy.
        public int LocalPort { get { return port != 0 ? port : OwnPort ?? UsualPort; } }
        public const int UsualPort = 1081;
        public string Address { get { return "127.0.0.1:" + LocalPort; } }
        /// Nothing leaves this computer past the server now.
        public bool IsClosed { get { return tunnel != null && (Tunnel == "on" || Tunnel == "waiting"); } }

        /// What to know while the proxy runs.
        public Issue Concern
        {
            get
            {
                if (!Running) return null;
                if (Tunnel == "waiting" && tunnelWhy == "vpn") return Issue.Tunnel("vpn");
                return !Online ? Issue.Offline : Trouble ?? WayProblem ?? (bypass > 2 ? Issue.Bypassed : null);
            }
        }
        public Scene Scene
        {
            get
            {
                if (Phase == Phase.Off && Problem != null) return Scene.Torn;
                if (Importing || Renewing || Loading >= 0 || Phase == Phase.Starting || Phase == Phase.Restarting) return Scene.Sweep;
                if (!Running) return Scene.Calm;
                return Concern != null ? Scene.Torn : Tunnel == "waiting" ? Scene.Sweep : Scene.Wave;
            }
        }
        public string Headline
        {
            get
            {
                if (Importing || Renewing) return "Проверяем…";
                if (Current == null) return "Добавьте профиль";
                switch (Phase)
                {
                    case Phase.Off: return EchBlock != null ? "Нельзя подключиться" : "Отключено";
                    case Phase.Starting: return "Подключаем…";
                    case Phase.Restarting: return "Перезапускаем…";
                    case Phase.Stopping: return "Отключаем…";
                    default: return Concern != null ? Concern.Title : Tunnel == "waiting" ? "Подключаемся снова…" : "Подключено";
                }
            }
        }
        /// Shown below the main button when there is something to know.
        public string Advice
        {
            get
            {
                if (Phase == Phase.Restarting && crossing) return "Сеть обрывает соединение, пробуем другой способ связи." + (IsClosed ? " Мимо сервера ничего не идёт." : "");
                if (Phase == Phase.Restarting)
                    return "Ядро неожиданно завершилось, попытка " + attempt + ". " + (IsClosed
                        ? "Мимо сервера ничего не идёт. Чтобы вернуть обычный интернет, нажмите кнопку."
                        : Reach == Reach.Sites ? "Сайты подождут и мимо сервера не откроются. Чтобы вернуть обычный интернет, нажмите кнопку."
                        : "Программы подождут на том же адресе.");
                return Concern == null ? null : Concern.Hint + (IsClosed && Concern != WayProblem ? " Мимо сервера ничего не идёт." : "");
            }
        }
        /// The line below the choice of the way.
        public string WayNote
        {
            get
            {
                switch (Reach)
                {
                    case Reach.All:
                        if (Tunnel == "on") return "Через сервер идёт всё: сайты, звонки и игры";
                        if (Tunnel == "waiting") return "Подключаемся снова, мимо сервера ничего не идёт";
                        if (Tunnel != null) return "Проверяем, что ничего не идёт мимо…";
                        return Phase == Phase.Starting ? "Подключаемся к серверу…" : Running ? "Звонки и игры идут мимо сервера" : "Сайты, звонки и игры, весь этот компьютер";
                    case Reach.Sites:
                        return "Сайты через сервер, звонки и игры идут мимо";
                    default: return Moved != 0 ? "Теперь другой адрес" : "Впишите в программы адрес";
                }
            }
        }

        // MARK: traffic

        public long Up { get; private set; }
        public long Down { get; private set; }
        public readonly List<double> Pace = new List<double>();
        public string Activity { get; private set; }
        /// Of this run before the bridge or the card was started again.
        long upBase, downBase, upLast, downLast, cardUpBase, cardDownBase;
        DateTime lastTraffic;
        int seconds, bypass;
        bool counting;

        int tries, askAt;
        static readonly Random chance = new Random();
        /// Longer and longer, and never the same: no browser knocks at a fixed beat.
        int Pause()
        {
            int least = Trouble == Issue.Frozen ? 25 : tries < 3 ? 4 : tries < 8 ? 12 : 35;
            return least + chance.Next(least);
        }

        async void Second()
        {
            seconds++;
            if (!Running) { Found = null; lookAt = 0; }
            else if (lookAt != 0 && seconds >= lookAt) { lookAt = 0; LookAtDiscord(); }
            if (!Running) tryCallsAt = 0;
            else if (tryCallsAt != 0 && seconds >= tryCallsAt) { tryCallsAt = 0; TryCalls(); }
            else if (seconds % 4 == 0 && !watching && CanHelpCalls && await Task.Run(() => Doctor.IsCalling)) WatchCall();
            // Who leaves it open for days hears of it as well. Without an answer it asks sooner.
            if (seconds % (askedForUpdate ? 21600 : 900) == 0) LookForUpdate(false);
            if (Running && !counting)
            {
                counting = true;
                int mine = run;
                var counted = bridge == null ? null : await bridge.Count();
                counting = false;
                if (mine == run && Running) Add(counted);
            }
            if (Running && seconds % 3 == 0 && Reach == Reach.Sites && proxied)
                bypass = proxy.IsOurs(port) || !Online ? 0 : bypass + 1;
            // While something is wrong, ask again, so that the window tells the truth soon.
            if (!Running || Trouble == null) { tries = 0; askAt = 0; }
            else if (askAt == 0) askAt = seconds + Pause();
            else if (seconds >= askAt) { tries++; askAt = seconds + Pause(); Ask(); }
            if (Running || Phase == Phase.Restarting) Tell();
        }
        void Add(KeyValuePair<long, long>? counted)
        {
            long up = upLast, down = downLast;
            if (counted.HasValue) { up = counted.Value.Key; down = counted.Value.Value; }
            if (up < upLast || down < downLast) { upBase += upLast; downBase += downLast; }
            upLast = up;
            downLast = down;
            long cardUp = 0, cardDown = 0;
            if (tunnel != null)
            {
                var card = Card();
                if (card != null)
                    try { var s = card.GetIPStatistics(); cardUp = s.BytesSent; cardDown = s.BytesReceived; } catch (NetworkInformationException) { }
                if (cardUp < cardUpNow || cardDown < cardDownNow) { cardUpBase += cardUpNow; cardDownBase += cardDownNow; }
                cardUpNow = cardUp;
                cardDownNow = cardDown;
            }
            long allUp = upBase + upLast + cardUpBase + cardUpNow, allDown = downBase + downLast + cardDownBase + cardDownNow;
            bool sent = allUp > Up, got = allDown > Down;
            Pace.Add(Math.Max(0, allUp - Up) + Math.Max(0, allDown - Down));
            if (Pace.Count > 40) Pace.RemoveAt(0);
            Up = allUp;
            Down = allDown;
            if (got || sent) { lastTraffic = DateTime.UtcNow; if (OnBeat != null) OnBeat(); }
            if (got) Activity = "Ответ получен";
            else if (sent) Activity = "Отправлены данные";
            else if (DateTime.UtcNow - lastTraffic > TimeSpan.FromSeconds(15)) Activity = "Ждём трафик";
        }
        long cardUpNow, cardDownNow;
        public Action OnBeat;
        static NetworkInterface Card()
        {
            try { return NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(i => i.Name == Names.Card); }
            catch (NetworkInformationException) { return null; }
        }
        void Forget()
        {
            Up = Down = upBase = downBase = upLast = downLast = cardUpBase = cardDownBase = cardUpNow = cardDownNow = 0;
            Pace.Clear();
            Activity = "Ждём трафик";
            lastTraffic = DateTime.MinValue;
            bypass = 0;
        }

        // MARK: on and off

        /// From the message about the tunnel straight to the mode that needs none.
        public bool CanFallBack { get; private set; }
        public void FallBack()
        {
            if (!Free) return;
            Problem = null;
            CanFallBack = false;
            Reach = Reach.Sites;
            Keep("reach", "sites");
            Start();
        }
        public void Toggle()
        {
            if (!CanToggle) return;
            if (Active || Phase == Phase.Starting) { Stop(); return; }
            if (Current == null) { Choose(); return; }
            if (EchBlock != null) { Show(Pane.Details); return; }
            Start();
        }
        /// Why all traffic cannot go through this profile. What the core sends past the server would come
        /// back to it through the tunnel, and a name would be asked for there.
        string Obstacle()
        {
            if (!TunnelClient.IsInstalled) return "absent";
            if (Current.SiteCount > 0) return "past";
            if (Current.HasDirectRules) return "rules";
            return Current.HasOnlyAddresses ? null : "name";
        }
        async void Start()
        {
            int mine = ++run;
            Phase = Phase.Starting;
            (attempt, Restarts, Moved, Answer) = (0, 0, 0, 0);
            Trouble = WayProblem = null;
            CanFallBack = false;
            WithoutUdp = crossing = false;
            Calls = null;
            leaveCalls.Cancel();
            leaveCalls = new System.Threading.CancellationTokenSource();
            if (Current.CallsByTcp && DateTime.UtcNow - Current.CallsSince > TimeSpan.FromDays(7)) Current.CallsByTcp = false;
            crossed = DateTime.MinValue;
            Notice = null;
            Forget();
            Tell();
            try
            {
                string obstacle = Reach == Reach.All ? Obstacle() : null;
                if (obstacle != null) throw Issue.Tunnel(obstacle);
                int usual = OwnPort ?? UsualPort;
                var taken = Current.OwnPorts;
                port = await Task.Run(() => Ports.Near(usual, taken));
                if (port == 0) throw Issue.Ports;
                taken.Add(port);
                corePort = 0;
                await StartCore(mine, taken);
                if (mine != run) return;
                // First the proof, then the change: who cannot be helped here keeps the usual internet.
                if (!await Prove(mine)) return;
                await StartBridge(mine);
                if (mine != run) return;
                if (port != usual) Moved = usual;
                if (Reach == Reach.All)
                {
                    // It is on only when the tunnel has shown the address of the server.
                    TakeTunnel();
                    return;
                }
                if (Reach == Reach.Sites) TakeProxy();
                Serve();
            }
            catch (Issue problem) { if (mine == run) Fail(problem); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.ComponentModel.Win32Exception)
            {
                Log.Note("start: " + e.GetType().Name + " " + e.HResult.ToString("x8"));
                if (mine == run) Fail(Issue.Engine);
            }
        }
        /// The server answers, and more than a greeting comes through. If one transport of the profile is
        /// frozen on the way, the other one may not be. False if this start is over.
        async Task<bool> Prove(int mine)
        {
            var profile = Current;
            int at = corePort;
            reason = null;
            string seen = null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            seen = await Task.Run(() => Trace.Ask(Trace.One, at, 8000));
            if (seen == null && mine == run) { watch.Restart(); seen = await Task.Run(() => Trace.Ask(Trace.Name, at, 4000)); }
            if (mine != run) return false;
            int time = (int)Math.Max(1, watch.ElapsedMilliseconds);
            // The ways differ for sites only, and a network can close either of them.
            bool other = profile.HasOtherWay;
            var flow = seen == null ? Trace.Flow.Frozen : await Task.Run(() => Trace.Weigh(at));
            if (mine != run) return false;
            Log.Note("server: " + (seen == null ? "silent, " + (reason ?? "no reason") : time + " ms") + ", load: " + flow + ", sites over " + (profile.SitesOver ?? "one way"));
            if (flow == Trace.Flow.Frozen && other)
            {
                Notice = "Пробуем другой способ связи…";
                Tell();
                string why = reason;
                bool calls = profile.CallsByTcp;
                Cross(profile);
                var old = core;
                core = null;
                await Task.Run(() => old.Stop());
                if (mine != run) return false;
                await StartCore(mine, new List<int> { port });
                if (mine != run) return false;
                watch.Restart();
                string now = await Task.Run(() => Trace.Ask(Trace.One, at, 8000));
                int took = (int)Math.Max(1, watch.ElapsedMilliseconds);
                var better = now == null ? Trace.Flow.Frozen : await Task.Run(() => Trace.Weigh(at));
                if (mine != run) return false;
                Notice = null;
                Log.Note("the other way: " + (now == null ? "silent" : took + " ms") + ", load: " + better + ", sites over " + profile.SitesOver);
                if (better == Trace.Flow.Frozen) { profile.OtherWay = !profile.OtherWay; profile.CallsByTcp = calls; reason = why ?? reason; }
                else
                {
                    (seen, time, flow) = (now, took, better);
                    try { vault.Save(profile); } catch (Issue) { }
                    Say("Сайты идут по " + profile.SitesOver + ", так сеть их пропускает", 8);
                }
            }
            if (seen == null) throw IsOnline() ? Issue.Reason(reason) : Issue.Offline;
            if (flow == Trace.Flow.Frozen) throw Issue.Frozen;
            Answer = time;
            Online = true;
            return true;
        }
        /// Pages take the other transport. If UDP was the bad one, calls leave it at the same time, and if it
        /// is the good one, they come back to it.
        static void Cross(Profile p)
        {
            bool udp = p.SitesOver == "HTTP/3";
            p.OtherWay = !p.OtherWay;
            (p.CallsByTcp, p.CallsSince) = (udp && p.CanMoveCalls, DateTime.UtcNow);
        }
        void Serve()
        {
            Phase = Phase.Running;
            Started = DateTime.UtcNow;
            lookAt = seconds + (Reach == Reach.All ? 14 : 3);
            tryCallsAt = seconds + 2 + chance.Next(4);
            if (Moved != 0 && Reach == Reach.Chosen) Say("Порт " + Moved + " занят, сейчас работает " + port, 8);
            Tell();
        }
        async Task StartCore(int mine, ICollection<int> taken)
        {
            var profile = Current;
            bool ech = RequireEch, all = Reach == Reach.All;
            bool again = corePort != 0;
            for (int n = 0; ; n++)
            {
                if (!again) corePort = await Task.Run(() => Ports.Near(UsualPort - 1, taken));
                if (corePort == 0) throw Issue.Ports;
                int at = corePort;
                await Task.Run(() => vault.Prepare(profile, at, ech, all));
                if (mine != run) return;
                var fresh = new CoreRun(vault.RunArguments, vault.Folder(profile));
                fresh.OnReason = reason => Later(mine, () => { if (core == fresh) Suspect(reason); });
                fresh.OnUdp = works => Later(mine, () =>
                {
                    if (!works && !WithoutUdp) Say("UDP не проходит, всё идёт по TCP", 8);
                    WithoutUdp = !works;
                });
                fresh.OnGone = () => Later(mine, () => { if (core == fresh) Lost(); });
                core = fresh;
                string said = await fresh.Start();
                if (mine != run) { fresh.Stop(); return; }
                if (said == null) return;
                core = null;
                Log.Note("the core has refused: " + (CoreRun.IsPort(said) ? "port" : said == "slow" ? "slow" : "profile"));
                if (said == "slow") throw Issue.Slow;
                if (!CoreRun.IsPort(said)) throw Issue.Failed;
                if (again || n == 5) throw Issue.Ports;
                taken.Add(at);
            }
        }
        async Task StartBridge(int mine)
        {
            for (int n = 0; n < 4; n++)
            {
                var fresh = new BridgeRun(home, port, corePort);
                fresh.OnGone = () => Later(mine, () => { if (bridge == fresh) BridgeLost(mine); });
                bridge = fresh;
                bool good = await fresh.Start();
                if (mine != run) { fresh.Kill(); return; }
                if (good) return;
                bridge = null;
                fresh.Kill();
                await Task.Delay(400);
                if (mine != run) return;
            }
            throw Issue.Engine;
        }
        /// The port stays closed until it is back, so the programs wait and do not go past it.
        async void BridgeLost(int mine)
        {
            if (!Active) return;
            Log.Note("the bridge has ended");
            bridge = null;
            try { await StartBridge(mine); }
            catch (Issue) { await Task.Delay(5000); if (mine == run && bridge == null) BridgeLost(mine); }
        }
        /// The core has ended without being asked. It is started again on the same port for as long as
        /// somebody wants it. Nothing in Windows changes meanwhile, so nothing goes past the server.
        async void Lost()
        {
            core = null;
            if (Phase == Phase.Starting) { Fail(Issue.Failed); return; }
            if (!Active) return;
            int mine = run;
            Log.Note("the core has ended");
            if (DateTime.UtcNow - Started > TimeSpan.FromMinutes(1)) attempt = 0;
            Phase = Phase.Restarting;
            while (true)
            {
                attempt++;
                Tell();
                await Task.Delay(attempt == 1 ? 700 : attempt == 2 ? 3000 : 10000);
                if (mine != run) return;
                try
                {
                    await StartCore(mine, new List<int> { port });
                    if (mine != run) return;
                    // A call in SOCKS5 has ports of the old core, and the bridge never notices that.
                    var old = bridge;
                    bridge = null;
                    if (old != null) await Task.Run(() => old.Kill());
                    if (mine != run) return;
                    await StartBridge(mine);
                    if (mine != run) return;
                    break;
                }
                catch (Issue problem)
                {
                    // These files will not get better.
                    if (problem == Issue.Changed && !IsClosed) { Fail(problem); return; }
                }
                catch (Exception e) when (e is IOException || e is System.ComponentModel.Win32Exception) { }
            }
            if (!crossing) Restarts++;
            crossing = false;
            Phase = Phase.Running;
            Started = DateTime.UtcNow;
            Say("Прокси снова работает");
            Ask();
            Tell();
        }
        void Fail(Issue problem)
        {
            Problem = problem;
            Pane = Pane.None;
            Leaving = false;
            Stop();
            if (OnShow != null) OnShow();
        }

        public void Stop()
        {
            if (Phase == Phase.Off || Phase == Phase.Stopping) return;
            run++;
            leaveCalls.Cancel();
            Phase = Phase.Stopping;
            Tell();
            // What came last goes first. So the programs get their old way back before the port closes.
            if (tunnel != null) tunnel.Stop();
            else Unwind();
        }
        async void Unwind()
        {
            bool back = await ReleaseProxy();
            var (oldBridge, oldCore, profile) = (bridge, core, Current);
            bridge = null;
            core = null;
            await Task.Run(() =>
            {
                if (oldBridge != null) oldBridge.Kill();
                if (oldCore != null) oldCore.Stop();
                if (profile != null) vault.Clean(profile);
            });
            port = corePort = 0;
            Phase = Phase.Off;
            Trouble = WayProblem = null;
            Leaving = false;
            if (!back && Problem == null)
                Problem = new Issue("Прежний прокси Windows не вернулся", "Откройте «Параметры», «Сеть и Интернет», «Прокси» и выключите там прокси с адресом 127.0.0.1. При следующем открытии Rayline попробует сам.");
            Tell();
            if (quitting && OnQuit != null) OnQuit();
        }

        // MARK: the ways

        public void Choose(Reach reach)
        {
            if (quitting || Phase == Phase.Stopping || Phase == Phase.Starting || Importing) return;
            bool same = reach == Reach;
            if (same && WayProblem == null) return;
            string obstacle = reach == Reach.All && Active ? Obstacle() : null;
            if (obstacle != null) { Problem = Issue.Tunnel(obstacle); Tell(); return; }
            Reach = reach;
            Keep("reach", reach == Reach.All ? "all" : reach == Reach.Sites ? "sites" : "chosen");
            WayProblem = null;
            Found = null;
            lookAt = seconds + (reach == Reach.All ? 18 : 3);
            if (Active)
            {
                // The new way first, so that nothing goes past the server in between.
                if (reach == Reach.All) { if (tunnel == null) TakeTunnel(); }
                else
                {
                    if (reach == Reach.Sites) TakeProxy(); else LeaveProxy();
                    if (tunnel != null) tunnel.Stop();
                }
            }
            Tell();
        }
        async void LeaveProxy() { await ReleaseProxy(); Tell(); }
        void TakeProxy()
        {
            try { proxy.Hold(port); proxied = true; bypass = 0; }
            catch (Issue problem) { WayProblem = problem; }
        }
        Task<bool> ReleaseProxy()
        {
            proxied = false;
            return Task.Run(() => { for (int i = 0; i < 3; i++) if (proxy.Release()) return true; return false; });
        }
        void TakeTunnel()
        {
            var fresh = new TunnelClient();
            tunnel = fresh;
            Tunnel = "starting";
            tunnelWhy = null;
            fresh.OnState = (state, why) => window.BeginInvoke(new Action(() => { if (tunnel == fresh) { Hear(state, why); Tell(); } }));
            fresh.Start(corePort, Current.Hosts);
            Tell();
        }
        void Hear(string state, string why)
        {
            if (state != "off")
            {
                Tunnel = state;
                tunnelWhy = why;
                if (state != "on") return;
                if (Phase == Phase.Starting) Serve();
                // Now the tunnel has everything, and the proxy of Windows is not needed.
                if (proxied && Reach == Reach.All) LeaveProxy();
                return;
            }
            tunnel = null;
            Tunnel = tunnelWhy = null;
            if (Phase == Phase.Stopping) { Unwind(); return; }
            if (why == "done") return;
            Log.Note("tunnel: " + why);
            if (Phase == Phase.Starting) { CanFallBack = why != "vpn" && why != "offline" && why != "server"; Fail(Issue.Tunnel(why)); return; }
            if (Reach != Reach.All) return;
            if (proxied)
            {
                // It was on already with the other choice, and that one still works.
                Reach = Reach.Sites;
                Keep("reach", "sites");
                Problem = Issue.Tunnel(why);
                if (OnShow != null) OnShow();
            }
            else Fail(Issue.Tunnel(why));
        }

        // MARK: the server

        /// Asks a page for its view of our address, through the server.
        public async void Ask()
        {
            if (!Running || Answer == -1) return;
            int mine = run, at = corePort, before = Answer;
            Answer = -1;
            Tell();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string seen = await Task.Run(() => Trace.Ask(Trace.One, at, 8000));
            long time = watch.ElapsedMilliseconds;
            if (seen == null && mine == run) { watch.Restart(); seen = await Task.Run(() => Trace.Ask(Trace.Name, at, 8000)); time = watch.ElapsedMilliseconds; }
            if (mine != run) return;
            Answer = seen == null ? 0 : (int)Math.Max(1, time);
            Online = seen != null || IsOnline();
            if (seen == null) { if (Running) Trouble = Issue.Reason(reason); }
            // The core has seen flows that fell silent. A small answer does not disprove that.
            else if (reason != null || Trouble != null) { await Weigh(mine); if (mine != run) return; }
            Tell();
        }
        string reason;
        DateTime crossed;
        bool weighing;
        async Task Weigh(int mine)
        {
            if (weighing) return;
            weighing = true;
            int at = corePort;
            var flow = await Task.Run(() => Trace.Weigh(at));
            weighing = false;
            if (mine != run || !Running) return;
            reason = null;
            if (flow != Trace.Flow.Frozen) { Trouble = null; return; }
            Log.Note("load: frozen");
            if (Current.HasOtherWay && DateTime.UtcNow - crossed > TimeSpan.FromMinutes(3) && core != null)
            {
                // The core begins anew with the other transport, and `Lost` does the rest.
                crossed = DateTime.UtcNow;
                Cross(Current);
                Log.Note("sites go over " + Current.SitesOver + " now");
                crossing = true;
                var old = core;
                await Task.Run(() => old.Stop());
                return;
            }
            Trouble = Issue.Frozen;
        }
        bool crossing;
        /// A flow has found no way. One failure between flows that work is no news yet.
        void Suspect(string why) { reason = why; if (Running) Ask(); }
        static bool IsOnline()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Any(i => i.OperationalStatus == OperationalStatus.Up &&
                    i.NetworkInterfaceType != NetworkInterfaceType.Loopback && i.Name != Names.Card &&
                    i.GetIPProperties().GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(System.Net.IPAddress.Any)));
            }
            catch (NetworkInformationException) { return true; }
        }
        int changes;
        /// The core notices a new address of this computer itself. Here only the window asks anew.
        async void NetworkChanged()
        {
            int mine = ++changes;
            await Task.Delay(1500);
            if (mine != changes || !Running) return;
            Online = IsOnline();
            Ask();
            Tell();
        }
        public void Woke() { NetworkChanged(); }

        // MARK: a program that does not work

        internal Doctor.Finding Found { get; private set; }
        int lookAt;
        /// Discord needs some seconds to notice that its old connections are dead.
        async void LookAtDiscord()
        {
            int mine = run, at = corePort;
            var reach = Reach;
            var found = await Task.Run(() =>
            {
                // It only helps, so nothing in it may disturb the connection.
                try { return Doctor.Look(reach, at); }
                catch (Exception e) { Log.Note("discord: " + e.GetType().Name); return null; }
            });
            if (mine != run || !Running || reach != Reach) return;
            Found = found;
            // Once more: a waiting Discord often comes back by itself.
            if (found != null && found.Cure != Doctor.Cure.AllTraffic) lookAt = seconds + 30;
            Tell();
        }
        public void CureDiscord()
        {
            var found = Found;
            if (found == null) return;
            if (found.Cure == Doctor.Cure.AllTraffic) { Found = null; Choose(Reach.All); return; }
            if (found.Cure == Doctor.Cure.Explain) { Problem = found.Issue; Tell(); return; }
            Found = null;
            lookAt = seconds + 25;
            Task.Run(() => Doctor.RestartDiscord());
            Say("Перезапускаем Discord", 4);
        }

        // MARK: calls

        /// What the last look at the way of calls has seen, for the report.
        public string Calls { get; private set; }
        int tryCallsAt;
        bool tryingCalls, watching;
        System.Threading.CancellationTokenSource leaveCalls = new System.Threading.CancellationTokenSource();
        /// Calls go over UDP to the server now, and there is another way for them.
        bool CanHelpCalls { get { return Running && !WithoutUdp && Current.CanMoveCalls && !Current.CallsByTcp && !Current.NeedsUdp && Reach != Reach.Sites && core != null; } }

        /// Soon after the start, before somebody calls.
        async void TryCalls()
        {
            if (tryingCalls || watching || !CanHelpCalls) return;
            tryingCalls = true;
            int mine = run, at = corePort;
            var stop = leaveCalls.Token;
            var line = await Task.Run(() =>
            {
                var first = Voice.Try(at, 4500, stop);
                if (first == null || !first.Bad) return first;
                Log.Note("calls: " + first + ", once more");
                System.Threading.Thread.Sleep(1200);
                return Voice.Try(at, 4500, stop);
            });
            tryingCalls = false;
            if (mine != run || line == null) return;
            Calls = line.ToString();
            Log.Note("calls: " + line);
            if (line.Bad && CanHelpCalls && !IsSlow()) MoveCalls();
        }
        /// Everything waits for the server, so it is not about UDP.
        bool IsSlow() { return Trouble != null || !Online; }

        async void WatchCall()
        {
            if (watching || tryingCalls || !CanHelpCalls) return;
            watching = true;
            int mine = run, at = corePort;
            var stop = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(leaveCalls.Token);
            var line = new Voice.Line();
            var began = DateTime.UtcNow;
            Log.Note("a call has begun");
            bool apart = Current.SitesOver != "HTTP/3";
            var look = Task.Run(() => Voice.Watch(at, stop.Token, line, apart));
            while (await Task.WhenAny(look, Task.Delay(3000)) != look)
                if (mine != run || at != corePort || !CanHelpCalls || !await Task.Run(() => Doctor.IsCalling)) stop.Cancel();
            bool bad = look.Status == TaskStatus.RanToCompletion && look.Result;
            watching = false;
            Log.Note("the call: " + (int)(DateTime.UtcNow - began).TotalSeconds + " s, " + line);
            if (mine != run) return;
            Calls = "в звонке: " + line;
            if (bad && CanHelpCalls && !IsSlow()) MoveCalls();
        }

        /// The core begins anew, as it reads its settings only then. `Lost` does the rest. It is kept, so
        /// that it happens once.
        async void MoveCalls()
        {
            var old = core;
            int mine = run;
            if (old == null || crossing) return;
            if (!Current.LeaveUdp()) return;
            try { vault.Save(Current); } catch (Issue) { }
            Log.Note("calls go over HTTP/2 now, sites over " + (Current.SitesOver ?? "one way"));
            crossing = true;
            Say("Сеть портит звонки по UDP, переводим их на TCP", 9);
            await Task.Run(() => old.Stop());
            await Task.Delay(9000);
            if (mine != run || !Running) return;
            // For the report: if it is no better now, it was not the way to the server.
            int at = corePort;
            var stop = leaveCalls.Token;
            var line = await Task.Run(() => Voice.Try(at, 4500, stop));
            if (mine != run || line == null) return;
            Calls += ", после перехода " + line;
            Log.Note("calls over HTTP/2: " + line);
        }

        // MARK: a newer build

        internal Update Newer { get; private set; }
        /// 0 to 1 while it is loaded, else negative.
        public double Loading { get; private set; } = -1;
        public bool Looking { get; private set; }
        public Issue UpdateProblem { get; private set; }
        bool askedForUpdate, offered;
        System.Threading.CancellationTokenSource stopLoading;
        int ProxyPort { get { return Running && bridge != null ? port : 0; } }

        /// At every start, and when somebody asks. The window offers it once in a run, after that a word
        /// at the top is enough.
        public async void LookForUpdate(bool byHand)
        {
            if (Looking || Loading >= 0) return;
            Looking = true;
            Tell();
            int at = ProxyPort;
            bool reached = false;
            var found = await Task.Run(() => Update.Look(at, out reached));
            Looking = false;
            askedForUpdate |= reached;
            if (found != null) Newer = found;
            Log.Note("update: " + (!reached ? "no answer" : found == null ? "none" : "build " + found.Build));
            if (byHand)
            {
                if (Newer != null) Show(Pane.Update);
                else Say(reached ? "Стоит последняя сборка" : "GitHub не ответил, попробуйте позже", 4);
            }
            else if (Newer != null && !offered && Pane == Pane.None && Problem == null && !Leaving && !Importing && Phase != Phase.Starting)
            {
                offered = true;
                Show(Pane.Update);
            }
            Tell();
        }
        public void StopLoading() { if (stopLoading != null) stopLoading.Cancel(); }
        public async void LoadUpdate()
        {
            if (Newer == null || Loading >= 0 || Importing || Renewing) return;
            var newer = Newer;
            int at = ProxyPort;
            UpdateProblem = null;
            Loading = 0;
            stopLoading = new System.Threading.CancellationTokenSource();
            var stop = stopLoading.Token;
            Tell();
            try
            {
                double told = 0;
                using (var setup = await Task.Run(() => newer.Fetch(Path.Combine(home, "update"), at, far =>
                {
                    if (far - told < 0.01 && far < 1) return;
                    told = far;
                    window.BeginInvoke(new Action(() => { if (Loading >= 0) { Loading = far; Tell(); } }));
                }, stop)))
                {
                    Loading = 1;
                    Tell();
                    bool on = Active;
                    if (on) Keep("resume", true);
                    await Task.Run(() => vault.Save());
                    // Windows asks for the permission. Then the setup closes this window itself.
                    try
                    {
                        var file = setup.Name;
                        await Task.Run(() => { using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, "--update") { UseShellExecute = true, Verb = "runas" })) { } });
                        Log.Note("update: the setup runs");
                        await Task.Delay(20000);
                    }
                    catch (System.ComponentModel.Win32Exception e)
                    {
                        if (on) Keep("resume", false);
                        // ERROR_CANCELLED: somebody has said no.
                        UpdateProblem = e.NativeErrorCode == 1223 ? new Issue("Обновление отложено", "Windows не получила разрешения. Можно обновиться в любой момент.")
                            : new Issue("Установщик не запустился", "Возможно, его остановил антивирус. Скачайте сборку вручную со страницы релизов.");
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException || e is System.Net.WebException || e is UnauthorizedAccessException)
            {
                Log.Note("update: " + e.GetType().Name);
                UpdateProblem = e is InvalidDataException ? new Issue("Файл обновления не прошёл проверку", "Он повреждён или подменён, поэтому Rayline его не запустил. Попробуйте ещё раз позже.")
                    : new Issue("Обновление не скачалось", "Связь с GitHub прервалась. Попробуйте ещё раз, лучше с включённым Rayline.");
            }
            Loading = -1;
            stopLoading = null;
            Tell();
        }
        /// What is left of the last one.
        void TidyUpdate()
        {
            try { string old = Path.Combine(home, "update"); if (Directory.Exists(old)) Directory.Delete(old, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // MARK: what the window asks for

        public async void Say(string text, double time = 2.5)
        {
            Notice = text;
            Tell();
            await Task.Delay(TimeSpan.FromSeconds(time));
            if (Notice == text) { Notice = null; Tell(); }
        }
        public void Show(Pane pane, Profile subject = null)
        {
            if (Importing || quitting) return;
            Leaving = false;
            if (pane == Pane.Sites && Pane != Pane.Sites) SitesFrom = Pane;
            Subject = subject;
            Pane = pane;
            if (pane != Pane.Code) { locked = null; CodeProblem = null; }
            SitesProblem = null;
            Tell();
        }
        /// A click beside the panel or Esc.
        public void Dismiss()
        {
            if (Importing) return;
            if (Problem != null) { Problem = null; CanFallBack = false; Tell(); }
            else if (Leaving) { Leaving = false; Tell(); }
            else Show(Pane.None);
        }
        bool reporting;
        /// For whoever helps from afar. Nothing leaves this computer before the person sends it.
        public async void CopyReport()
        {
            if (reporting) return;
            reporting = true;
            Say("Собираем отчёт…", 30);
            string text = await Task.Run(Report.Of(this, home, Running ? corePort : 0));
            reporting = false;
            try { Clipboard.SetText(text); Copied = true; Say("Отчёт скопирован, вставьте его в чат", 5); }
            catch (System.Runtime.InteropServices.COMException) { Say("Буфер обмена занят, попробуйте ещё раз", 4); }
            await Task.Delay(5000);
            Copied = false;
            Tell();
        }
        public bool Copied { get; private set; }
        public bool Reporting { get { return reporting; } }
        public void CopyAddress()
        {
            try { Clipboard.SetText(Address); Say("Адрес скопирован"); }
            // Another program holds it just now.
            catch (System.Runtime.InteropServices.COMException) { }
        }
        /// The cross of the window. True if it may go at once.
        public bool Close()
        {
            if (Importing) return false;
            if (Phase == Phase.Off) return true;
            Leaving = true;
            Tell();
            return false;
        }
        public void Stay() { Leaving = false; Pane = Pane.None; Tell(); if (OnHide != null) OnHide(); }
        public void Quit()
        {
            quitting = true;
            Leaving = false;
            if (Phase == Phase.Off) { if (OnQuit != null) OnQuit(); return; }
            Stop();
        }
        /// Windows ends or the person logs out. There are only seconds.
        public void Hurry()
        {
            proxy.Release();
            if (tunnel != null) tunnel.Drop();
            if (core != null) core.Stop(700);
        }

        // MARK: profiles

        byte[] locked;
        public Issue CodeProblem { get; private set; }
        public Issue SitesProblem { get; private set; }

        public void Choose()
        {
            if (!Free) return;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Добавить профиль Rayline",
                Filter = "Профиль Rayline (*.rayline, client.json)|*.rayline;client.json|Все файлы|*.*",
            };
            if (dialog.ShowDialog() == true) Receive(new[] { dialog.FileName });
        }
        /// Files from the Explorer, in whatever state the app is.
        public void Receive(string[] files)
        {
            if (files.Length == 0 || Importing || quitting) return;
            if (files.Length > 1) { Problem = Issue.Single; Tell(); return; }
            if (!Free) { Problem = new Issue("Сначала отключитесь", "Затем откройте файл профиля ещё раз."); Tell(); return; }
            string path = files[0];
            Load(() => vault.Add(path), () => File.ReadAllBytes(path));
        }
        /// Only a click or Ctrl+V leads here, the app never looks into the clipboard by itself.
        public void Paste()
        {
            if (Importing || quitting) return;
            string text = "";
            try { text = Clipboard.GetText().Trim(); } catch (System.Runtime.InteropServices.COMException) { }
            if (!text.StartsWith(Vault.Line)) Problem = Issue.NoLine;
            else if (!Free) Problem = new Issue("Сначала отключитесь", "Затем вставьте строку ещё раз.");
            else
            {
                var line = System.Text.Encoding.UTF8.GetBytes(text);
                Load(() => vault.Share(line, null), () => line);
            }
            Tell();
        }
        public void Unlock(string code)
        {
            if (!Free || locked == null || !Code.IsComplete(code)) return;
            var share = locked;
            CodeProblem = null;
            Load(() => vault.Share(share, code), () => share);
        }
        public void ClearCodeProblem() { if (CodeProblem != null) { CodeProblem = null; Tell(); } }
        async void Load(Func<Profile> work, Func<byte[]> again)
        {
            Problem = null;
            Importing = true;
            Tell();
            try
            {
                var p = await Task.Run(work);
                bool fresh = Profiles.All(o => o.Id != p.Id);
                if (fresh) Profiles.Add(p); else p = Profiles.First(o => o.Id == p.Id);
                Importing = false;
                Select(p);
                Say(fresh ? "Профиль добавлен" : "Профиль уже в списке");
            }
            catch (NeedsCode)
            {
                Importing = false;
                try { var share = again(); Show(Pane.Code); locked = share; } catch (IOException) { Problem = Issue.File; }
            }
            catch (Issue problem)
            {
                Importing = false;
                if (Pane == Pane.Code && (problem == Issue.CodeTypo || problem == Issue.CodeWrong)) CodeProblem = problem;
                else { Show(Pane.None); Problem = problem; }
            }
            Tell();
        }
        public void Select(Profile p)
        {
            if (!Free) return;
            Current = p;
            Keep("chosen", p.Id);
            Forget();
            Show(Pane.None);
        }
        public void Rename(Profile p, string name)
        {
            if (!Free) return;
            try { vault.Rename(p, name); Show(Pane.Profiles); } catch (Issue problem) { Problem = problem; Tell(); }
        }
        public void Remove(Profile p)
        {
            if (!Free) return;
            try
            {
                vault.Remove(p);
                Profiles.Remove(p);
                if (Current == p) { Current = Profiles.FirstOrDefault(); Keep("chosen", Current == null ? null : Current.Id); }
                Show(Profiles.Count == 0 ? Pane.None : Pane.Profiles);
            }
            catch (Issue problem) { Problem = problem; Tell(); }
        }
        public void SetEch(bool on) { if (Free) { RequireEch = on; Keep("ech", on); Tell(); } }
        /// Nil for the one of this app.
        public void SetPort(int? value)
        {
            if (!Free) return;
            OwnPort = value;
            Keep("port", value.HasValue ? Json.Number(value.Value) : Json.Null);
            Tell();
        }
        public void SetPadding(string padding)
        {
            if (!Free || Current == null) return;
            string old = Current.Padding;
            Current.Padding = padding;
            try { vault.Save(Current); } catch (Issue problem) { Current.Padding = old; Problem = problem; }
            Tell();
        }
        public async void SetSites(string sites, bool homeToo)
        {
            if (!Free || Current == null) return;
            var p = Current;
            SitesProblem = null;
            Importing = true;
            Tell();
            try { await Task.Run(() => vault.SetSites(p, sites, homeToo)); Importing = false; Show(SitesFrom); }
            catch (Issue problem) { Importing = false; if (Pane == Pane.Sites) SitesProblem = problem; else Problem = problem; }
            Tell();
        }
        public async void Renew()
        {
            if (!Free || Current == null) return;
            var old = Current;
            Renewing = true;
            Tell();
            try
            {
                var fresh = await Task.Run(() => vault.Renew(old));
                Profiles[Profiles.IndexOf(old)] = fresh;
                Current = fresh;
                Say("Вид соединения обновлён");
            }
            catch (Issue problem) { Problem = problem; }
            Renewing = false;
            Tell();
        }

        public static string Volume(long bytes)
        {
            double n = bytes;
            string[] units = { "Б", "КиБ", "МиБ", "ГиБ", "ТиБ" };
            int i = 0;
            while (n >= 1024 && i < units.Length - 1) { i++; n /= 1024; }
            return n.ToString(n >= 100 || i == 0 ? "0" : "0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + " " + units[i];
        }
        public string Speed
        {
            get
            {
                double bits = (Pace.Count == 0 ? 0 : Pace[Pace.Count - 1]) * 8;
                double n = bits >= 1e9 ? bits / 1e9 : bits >= 1e6 ? bits / 1e6 : bits / 1e3;
                return n.ToString(n < 10 && bits >= 1e6 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') +
                    (bits >= 1e9 ? " Гбит/с" : bits >= 1e6 ? " Мбит/с" : " Кбит/с");
            }
        }
    }
}
