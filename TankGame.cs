using System;
using System.IO;
using System.Text.Json;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using FontStashSharp;
using Microsoft.Xna.Framework.Audio;
using Steamworks;

using TanksRebirth.Internals;
using TanksRebirth.Internals.Common;
using TanksRebirth.Internals.Common.Utilities;
using TanksRebirth.Internals.UI;
using TanksRebirth.Internals.Common.IO;
using TanksRebirth.Internals.Common.Framework.Input;
using TanksRebirth.Internals.Common.Framework.Audio;
using TanksRebirth.Internals.Common.Framework;
using TanksRebirth.GameContent;
using TanksRebirth.GameContent.UI;
using TanksRebirth.GameContent.ModSupport;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.Systems.PingSystem;
using TanksRebirth.GameContent.Systems;
using TanksRebirth.Graphics;
using TanksRebirth.Graphics.DynamicLighting;
using TanksRebirth.Localization;
using TanksRebirth.Net;
using TanksRebirth.IO;
using TanksRebirth.Achievements;
using TanksRebirth.GameContent.RebirthUtils;
using TanksRebirth.GameContent.Speedrunning;
using TanksRebirth.GameContent.UI.MainMenu;
using TanksRebirth.GameContent.UI.LevelEditor;
using TanksRebirth.GameContent.Systems.ParticleSystem;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.Systems.LevelSystem;
using TanksRebirth.GameContent.Tanks;
using TanksRebirth.GameContent.Tanks.AI;
using TanksRebirth.GameContent.Systems.Coordinates;
using TanksRebirth.Graphics.Shaders;

namespace TanksRebirth;

#pragma warning disable CS8618, CA2211
public class TankGame : Game {
    // ### STRINGS ###
    public string MOTD { get; private set; }
    public readonly string GameDirectory;
    public static readonly string ExePath = Assembly.GetExecutingAssembly().Location.Replace(@$"\{nameof(TanksRebirth)}.dll", string.Empty);
    public static readonly string SaveDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Tanks Rebirth");

    // ### BOOLEANS ###

    public static bool IsCrashInfoVisible;
    bool _wasActive;
    internal static bool viewFrameSimple;
    internal static bool gameUiDraw = true;
    internal static bool miceForceDrawOverride = true;
    public static bool MouseUIHover;

    // ### STRUCTURES / CLASSES ###

    /// <summary>The JSON manager/serializer/deserializer for the game's settings.</summary>
    public static JsonHandler<GameConfig> ConfigLoader;
    public static GameConfig Settings;

    Vector2 _mouseOld;

    public static TankGame Instance { get; private set; }
    /// <summary>The user's save data.</summary>
    public static TanksSaveFile SaveFile { get; private set; } = new();
    /// <summary>The game time for the previous logic loop.</summary>
    public static GameTime LastGameTime { get; private set; }
    /// <summary>The handle of the game's logging file. Used to write information to a file that can be read after the game closes.</summary>
    public static Logger ClientLog { get; private set; }

    public static Language GameLanguage = new();

    /// <summary>How long the process/game has been open.</summary>
    public static Stopwatch CurrentSessionTimer = new();

    /// <summary>Counts the average FPS over the entire lifespan of the process/game.</summary>
    public static readonly FpsTracker FPSTracker = new();
    public readonly GraphicsDeviceManager Graphics;

    /// <summary>The index/vertex buffer used to render to a framebuffer.</summary>
    public static SpriteBatch SpriteRenderer;

    public static VersionChecker VersionChecker;
    public static AchievementPopupHandler VanillaAchievementPopupHandler;

    public static RenderTarget2D GameFrameBuffer;

    public static RasterizerState _cachedState;

    public static RebirthMouse[] PlayerMice = new RebirthMouse[GameHandler.MAX_PLAYERS];

    // ### EVENTS ###

    public static event EventHandler<IntPtr> OnFocusLost;
    public static event EventHandler<IntPtr> OnFocusRegained;

    public static event Action<GameTime> PreDrawBackBuffer;

    public delegate void OnResolutionChangedDelegate(int newX, int newY);
    public static event OnResolutionChangedDelegate OnResolutionChanged;

    public static GameConsole IngameConsole;

    /// <summary>A queue of actions to be taken on the main thread.
    /// <br></br>This is particularly useful for performing things on the main thread when you are processing on other threads.</summary>
    public static ConcurrentQueue<Action> MainThreadTasks = [];
    public static Task<T> MainThreadEnqueue<T>(Func<T> func) {
        var tcs = new TaskCompletionSource<T>();

        MainThreadTasks.Enqueue(() => {
            try {
                var result = func();
                tcs.SetResult(result);
            } catch (Exception ex) {
                tcs.SetException(ex);
            }
        });

        return tcs.Task;
    }
    /// <summary>
    /// Does a specified action and returns the result. If the context is on the main thread, the function is preformed regularly, otherwise, it waits for a function to execute on the main thread and returns the result.
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="func"></param>
    /// <returns></returns>
    public static T ThreadAgnostic<T>(Func<T> func) {
        if (RuntimeData.IsMainThread) return func();
        else return MainThreadEnqueue(() => func()).GetAwaiter().GetResult();
    }

    public TankGame() : base() {
        // prepare IO
        Directory.CreateDirectory(SaveDirectory);
        Directory.CreateDirectory(Path.Combine(SaveDirectory, "Resource Packs", "Scene"));
        Directory.CreateDirectory(Path.Combine(SaveDirectory, "Resource Packs", "Tank"));
        Directory.CreateDirectory(Path.Combine(SaveDirectory, "Resource Packs", "Music"));
        Directory.CreateDirectory(Path.Combine(SaveDirectory, "Logs"));
        Directory.CreateDirectory(Path.Combine(SaveDirectory, "Backup"));
        ClientLog = new(Path.Combine(SaveDirectory, "Logs"), "tanks_rebirth_client");
        IngameConsole = new GameConsole(this);
        IngameConsole.Log($"args: {string.Join(", ", GameLauncher.Args)}", Color.Aqua);
        ClientLog.OnLogWrite += WriteToIngameConsole;

        GameDirectory = Directory.GetCurrentDirectory();

        // for .targets use
        Environment.SetEnvironmentVariable("TANKSREBIRTH_DIR", GameDirectory, EnvironmentVariableTarget.User);    // for IDEs
        Environment.SetEnvironmentVariable("TANKSREBIRTH_DIR", GameDirectory, EnvironmentVariableTarget.Process); // for in-game compile

        var madeTargets = ModLoader.TryMakeTargetsFile();

        if (madeTargets)
            ClientLog.Write("Created new TanksRebirth.targets file.", RebirthLogLevel.Info);
        else
            ClientLog.Write("TanksRebirth.targets already exists, skipping.", RebirthLogLevel.Info);

        // logging speaks for itself
        Task.Run(() => {
            try {
                ClientLog.Write("Obtaining message of the day (MOTD) from GitHub...", RebirthLogLevel.Info);
                var bytes = WebUtils.DownloadWebFile(
                    "https://raw.githubusercontent.com/RighteousRyan1/tanks_rebirth_motds/master/motd.txt",
                    out var name, out var status);
                MOTD = System.Text.Encoding.Default.GetString(bytes);
            } catch {
                // in the case that an HTTPRequestException is thrown (no internet access)
                ClientLog.Write("Failed to obtain MOTD. Falling back to offline MOTDs.", RebirthLogLevel.Warn);
                MOTD = LocalizationRandoms.GetRandomMotd();
            }
            ClientLog.Write("MOTD: " + MOTD, RebirthLogLevel.Info);
        });

        // check if platform is windows, mac, or linux
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            RuntimeData.OS = OSPlatform.Windows;
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) {
            RuntimeData.OS = OSPlatform.OSX;
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) {
            RuntimeData.OS = OSPlatform.Linux;
        }

        // ClientLog.Write("pp:" + RuntimeInformation.FrameworkDescription, RebirthLogLevel.Info);
        ClientLog.Write($"OS: {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}", RebirthLogLevel.Info);

        // IOUtils.SetAssociation(".mission", "MISSION_FILE", "TanksRebirth.exe", "Tanks Rebirth mission file");

        Graphics = new(this) {
            PreferHalfPixelOffset = true,
            HardwareModeSwitch = false,
            IsFullScreen = false,
            // stencil is used to stop overlapping tank tracks from stacking up
            PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8,
            GraphicsProfile = GraphicsProfile.HiDef
        };

        Content.RootDirectory = "Content";
        Instance = this;
        Window.AllowUserResizing = true;

        IsMouseVisible = false;

        FontGlobals.RebirthFontSystem = new();

        RuntimeData.GameVersion = typeof(TankGame).Assembly.GetName().Version!;
        RuntimeData.ShortVersion = StringUtils.RemoveTrailingZeros(RuntimeData.GameVersion);

        ClientLog.Write(
            $"Running {typeof(TankGame).Assembly.GetName().Name} on version '{RuntimeData.GameVersion}'",
            RebirthLogLevel.Info);
    }

    private void WriteToIngameConsole(Assembly assembly, string data, RebirthLogLevel logType) {
        var color = logType switch {
            RebirthLogLevel.Info => Color.Orange,
            RebirthLogLevel.Warn => Color.IndianRed,
            RebirthLogLevel.ErrorFatal => Color.Red,
            RebirthLogLevel.ErrorSilent => Color.OrangeRed,
            RebirthLogLevel.Debug => Color.MediumPurple,
            _ => Color.Green
        };
        IngameConsole?.Log($"[{assembly.GetName().Name}] [{logType}] " + data, color);
    }

    protected override void Initialize() {
        try {
            if (File.Exists(Path.Combine(SaveFile.Directory, SaveFile.Name)))
                SaveFile.Deserialize();

            ClientLog.Write("Save file loaded.", RebirthLogLevel.Info);

            CameraGlobals.Initialize(GraphicsDevice);
            if (Debugger.IsAttached && SteamAPI.IsSteamRunning()) {
                ClientLog.Write("Initialising SteamWorks API...", RebirthLogLevel.Debug);
                SteamworksUtils.Initialize();

                SteamworksUtils.SetSteamStatus("Tanks Rebirth");
            }
            Window.Title = "Tanks Rebirth";

            CurrentSessionTimer.Start();
            PingMenu.Initialize();

            GameHandler.MapEvents();
            ClientLog.Write($"Mapped events.", RebirthLogLevel.Info);

            DiscordRichPresence.Load();
            ClientLog.Write($"Loaded Discord Rich Presence.", RebirthLogLevel.Info);

            // systems = ReflectionUtils.GetInheritedTypesOf<IGameSystem>(Assembly.GetExecutingAssembly());

            SpriteRenderer = new(GraphicsDevice);

            Graphics.PreferMultiSampling = true;
            Graphics.ApplyChanges();

            ClientLog.Write($"Applying changes to graphics device... ({Graphics.PreferredBackBufferWidth}x{Graphics.PreferredBackBufferHeight})", RebirthLogLevel.Info);
            ClientLog.Write($"Loaded save data.", RebirthLogLevel.Info);

            VanillaAchievements.InitializeToRepository();
            ClientLog.Write("Loaded achievements.", RebirthLogLevel.Info);
            IntermissionSystem.InitializeAllStartupLogic();
            TextureGlobals.Populate();

            VanillaAchievementPopupHandler = new(VanillaAchievements.Repository);

            // AIManager.AITaskInit();
            AIManager.StartThreads();
            ClientLog.Write("Tank AI Threads started.", RebirthLogLevel.Info);

            // one per possible player: only the ones in use are active
            for (int i = 0; i < PlayerMice.Length; i++)
                PlayerMice[i] = new RebirthMouse(PlayerID.PlayerTankColors[i], PlayerID.PlayerTankColorsBright[i], i) { IsActive = i == 0 };

            InputUtils.OnGamePadConnected += pad =>
                ClientLog.Write($"Gamepad {pad} connected ({InputUtils.GamePads[pad].Identifier}).", RebirthLogLevel.Info);
            InputUtils.OnGamePadDisconnected += pad => ClientLog.Write($"Gamepad {pad} disconnected.", RebirthLogLevel.Info);
            LocalPlayers.OnNotice += LocalPlayers_OnNotice;

            base.Initialize();
        } catch (Exception e) when (!Debugger.IsAttached) {
            ReportError(e);
        }
    }
    void LocalPlayers_OnNotice(LocalPlayerNotice notice, int player) {
        ClientLog.Write($"Player {player + 1}: {notice} (gamepad {LocalPlayers.GetGamepad(player)}, keyboard player {PlayerTank.KbPlayer + 1}, {LocalPlayers.Count} players).", RebirthLogLevel.Info);
        if (notice == LocalPlayerNotice.Joined)
            PlayerMice[player].Position = WindowUtils.WindowCenter;
        SoundPlayer.PlaySoundInstance("Assets/sounds/menu/menu_tick.ogg", SoundContext.Effect);
    }

    /// <summary>Whether the mouse is needed for something else than playing, whoever the keyboard player is.</summary>
    static bool MouseNeededForUI => MainMenuUI.IsActive || GameUI.Paused || LevelEditorUI.IsActive || CampaignCompleteUI.IsViewingResults;
    // the player that the keyboard had before going online
    static int _offlineKbPlayer;

    readonly JsonSerializerOptions _options = new() {
        WriteIndented = true,
        IncludeFields = true
    };
    protected override void OnExiting(object sender, ExitingEventArgs args) {
        ClientLog.Write($"Handling termination process...", RebirthLogLevel.Info);

        // update game-related numbers
        SaveFile.TimePlayed += CurrentSessionTimer.Elapsed;

        Settings.Control.PlayerUsingKeyboard = LocalPlayers.KeyboardPreference;

        // save everything related to game-data
        ConfigLoader.Serialize(true);

        SaveFile.ExpLevel = GameHandler.ExpBar.Level + GameHandler.ExpBar.Value;
        SaveFile.Serialize();

        WiimoteSystem.TryDisconnect();

        DiscordRichPresence.Terminate();

        CurrentSessionTimer.Stop();

        // since yeah?
        AIManager.RunThreads = false;

        // await AIManager.StopAITasksAsync();
        ClientLog.Write("Tank AI Threads stopped.", RebirthLogLevel.Info);
        // write end-life metrics

        ClientLog.Write($"Average overall FPS: {FPSTracker.AverageFPS}", RebirthLogLevel.Info);
        ClientLog.Write($"Session time: {CurrentSessionTimer.Elapsed.StringFormat()}", RebirthLogLevel.Info);

        ClientLog.Dispose();
    }
    static void PreloadContent() {
        // TODO: is it emportant that these paths are all hardcoded? i'm doubtful.
        // do more dynamically..?

        string[] textures = [
            // Misc
            "Assets/christmas/snowflake_0",
            "Assets/christmas/snowflake_1",
            "Assets/christmas/snow",
            "Assets/textures/misc/ring",
            "Assets/textures/smoke/smokenade",
            "Assets/textures/smoke/smoke",
            "Assets/textures/misc/tank_rock",
            "Assets/textures/misc/tank_rock_2",
            "Assets/textures/ingame/block_shadow_h",
            "Assets/textures/ingame/block_other_c",
            "Assets/textures/misc/mouse_dot",
            "Assets/textures/misc/cursor_1",
            "Assets/textures/misc/tank_smokes",
            "Assets/textures/misc/tank_smokes",

            "Assets/textures/secret/ziggy",
            "Assets/textures/secret/bk_cypher",
            
            
            // Owner Textures
            "Assets/textures/tank_shadow",
            "Assets/textures/bullet/bullet",
            "Assets/textures/bullet/flame",
            "Assets/textures/bullet/smoketrail",
            "Assets/textures/bullet/explosive_bullet",
            "Assets/textures/misc/armor",

            "Assets/textures/deathmark/deathmark_blue",
            "Assets/textures/deathmark/deathmark_red",
            "Assets/textures/deathmark/deathmark_green",
            "Assets/textures/deathmark/deathmark_yellow",
            "Assets/textures/deathmark/deathmark_white",

            "Assets/textures/tank_footprint",
            "Assets/textures/tank_footprint_alt",

            "Assets/textures/mine/mine_env",
            "Assets/textures/mine/mine_shadow",
            "Assets/textures/mine/explosion",

            // UI
            "Assets/textures/ui/bullet_ui",
            "Assets/UIPanelBackground",
            "Assets/textures/ui/ping/ping_tex",
            "Assets/textures/ui/chatalert",
            "Assets/textures/ui/chevron_border",
            "Assets/textures/ui/chevron_inside",
            "Assets/textures/misc/light_particle",
            "Assets/textures/misc/tank_smokes",
            "Assets/textures/misc/bot_hit",
            "Assets/textures/ui/tank_background_billboard",
            "Assets/textures/ui/playertank2d",
            "Assets/textures/ui/tnk_bonus_star",
            "Assets/textures/ui/tnk_bonus_base",
            "Assets/textures/ui/banner",
            "Assets/textures/ui/grades",
            "Assets/textures/ui/scoreboard_inner",
            "Assets/textures/ui/scoreboard_outer",
            "Assets/textures/ui/tank2d",
            "Assets/textures/ui/trophy",
            "Assets/textures/ui/achievement/secret",
        ];

        /*var parent = Directory.GetFiles("Content\\Assets");
        var subDirs = Directory.GetDirectories("Content\\Assets", "*", SearchOption.AllDirectories);

        for (int i = 0; i < subDirs.Length; i++) {
            var subDir = subDirs[i];

            var files = Directory.GetFiles(subDir).Where(x => x.EndsWith(".png")).ToArray();

            for (int j = 0; j < files.Length; j++) {
                var file = files[j];

                textures.Add(Path.GetFileNameWithoutExtension(file));
            }
        }*/

        GameResources.MassPreloadAssets<Texture2D, TexturePreloadSettings>(
            textures
        , new TexturePreloadSettings { });

        // Prefix with Content for compatibility reasons with old code.
        // Done mostly dynamcially, because easier than hardcoding for 20 minutes each audio.
        List<string> sounds = [];

        // ~~ Vanilla audio ~~
        // sounds.AddRange(Directory.GetFiles("Content/Assets/music"));
        sounds.AddRange(Directory.GetFiles("Content", "*.ogg", SearchOption.AllDirectories));

        // ~~ Sound Effects ~~
        // sounds.AddRange(Directory.GetFiles("Content/Assets/sounds", "*.ogg", SearchOption.AllDirectories));

        GameResources.MassPreloadAssets<SoundEffect, TexturePreloadSettings>(
            sounds.ToArray()
            , default);
    }
    protected override void LoadContent() {
        try {
            PreloadContent();
            var s = Stopwatch.StartNew();

            RuntimeData.MainThreadId = Environment.CurrentManagedThreadId;

            Task.Run(() => {
                RuntimeData.CompSpecs = ComputerSpecs.GetSpecs(out bool error);

                if (error) {
                    ClientLog.Write(
                        "Unable to load computer specs: Error.",
                        RebirthLogLevel.Warn);
                }
                else {
                    ClientLog.Write($"CPU: {RuntimeData.CompSpecs.CPU}", RebirthLogLevel.Info);
                    ClientLog.Write($"GPU: {RuntimeData.CompSpecs.GPU}", RebirthLogLevel.Info);
                    ClientLog.Write($"Physical Memory (RAM): {RuntimeData.CompSpecs.RAM}", RebirthLogLevel.Info);
                }

                if (!RuntimeData.CompSpecs.Equals(default) && !error) {
                    var profiler = new SpecAnalysis(RuntimeData.CompSpecs.GPU, RuntimeData.CompSpecs.CPU, RuntimeData.CompSpecs.RAM);

                    profiler.Analyze(false, out var ramr, out var gpur, out var cpur);

                    //ChatSystem.SendMessage(ramr, Color.White);
                    //ChatSystem.SendMessage(gpur, Color.White);
                    //ChatSystem.SendMessage(cpur, Color.White);

                    // ChatSystem.SendMessage(profiler.ToString(), Color.Brown);

                    ClientLog.Write("Sucessfully analyzed hardware.", RebirthLogLevel.Info);
                }
                else {
                    ClientLog.Write("Failed to analyze hardware.", RebirthLogLevel.Warn);
                }
            });

            // I forget why this check is needed...
            ChatSystem.Initialize();

            _cachedState = GraphicsDevice.RasterizerState;

            UIElement.UIPanelBackground = GameResources.GetGameResource<Texture2D>("Assets/UIPanelBackground");

            Thunder.SoftRain = new OggAudio("Content/Assets/sounds/ambient/env/soft_rain.ogg");
            Thunder.SoftRain.Instance.Volume = 0;
            Thunder.SoftRain.Instance.IsLooped = true;

            OnFocusLost += TankGame_OnFocusLost!;
            OnFocusRegained += TankGame_OnFocusRegained!;

            TextureGlobals.CreateDynamicTexturesAsync(GraphicsDevice);

            var settingsPath = Path.Combine(SaveDirectory, "settings.json");
            ConfigLoader = new(new GameConfig(), _options, settingsPath);
            Settings = File.Exists(settingsPath) ? ConfigLoader.Deserialize() : ConfigLoader.Object;
            if (!File.Exists(settingsPath))
                ConfigLoader.Serialize(true);

            // english is loaded so fallback characters work.
            FontGlobals.LoadLocalizedFont(LangCode.English);
            FontGlobals.LoadLocalizedFont(Settings.Language);

            LocalPlayers.LoadKeyboardPreference(Settings.Control.PlayerUsingKeyboard);

            FontGlobals.RebirthFont = FontGlobals.RebirthFontSystem.GetFont(35);
            FontGlobals.RebirthFontLarge = FontGlobals.RebirthFontSystem.GetFont(120);
            ClientLog.Write($"Loaded fonts.", RebirthLogLevel.Info);

            RuntimeData.LaunchTime = DateTime.Now;
            RuntimeData.IsSouthernHemi = RegionUtils.IsSouthernHemisphere(RegionInfo.CurrentRegion.EnglishName);

            if (RuntimeData.IsSouthernHemi)
                ClientLog.Write("User is in the southern hemisphere.", RebirthLogLevel.Info);
            else
                ClientLog.Write("User is in the northern hemisphere.", RebirthLogLevel.Info);

            ClientLog.Write($"Loaded user settings.", RebirthLogLevel.Info);

            #region Config Initialization

            Graphics.SynchronizeWithVerticalRetrace = Settings.Display.Vsync;
            WindowUtils.ChangeWindowKind(Settings.Display.WindowKind);
            PlayerTank.MoveUp.ForceReassign(Settings.Control.UpKeybind);
            PlayerTank.MoveDown.ForceReassign(Settings.Control.DownKeybind);
            PlayerTank.MoveLeft.ForceReassign(Settings.Control.LeftKeybind);
            PlayerTank.MoveRight.ForceReassign(Settings.Control.RightKeybind);
            PlayerTank.PlaceMine.ForceReassign(Settings.Control.MineKeybind);
            GameScene.Theme = Settings.Theme.GameTheme;

            /*if (!IsSouthernHemi ? LaunchTime.Month != 12 : LaunchTime.Month != 7)
                MapRenderer.Theme = Settings.GameTheme;
            else
                MapRenderer.Theme = MapTheme.Christmas;*/

            // GameScene.Theme = MapTheme.Christmas;

            TankFootprint.ShouldTracksFade = Settings.Gameplay.FadeFootprints;
            Tank.ShowTeamVisuals = Settings.Gameplay.ShowTeamVisuals;
            GraphicsSettings.ApplyEffects();

            ClientLog.Write($"Applied user settings.", RebirthLogLevel.Info);

            Tank.SetAssetNames();

            GameHandler.Initialize();

            TankMusicSystem.SetAssetAssociations();
            GameScene.LoadTexturePack(Settings.Theme.MapPack);
            TankMusicSystem.LoadSoundPack(Settings.Theme.MusicPack);
            Tank.LoadTexturePack(Settings.Theme.TankPack);
            Graphics.ApplyChanges();

            Language.LoadLang(Settings.Language, out GameLanguage);
            // Language.GenerateLocalizationTemplate("en_US.loc");

            Achievement.MysteryTexture = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/achievement/secret");

            GameResources.EnsurePreloadedAssetsArePreloaded();
            GameHandler.SetupGraphics();
            LightManager.Initialize(GraphicsDevice); // dynamic lighting (F7 = presets, F8 = before/after)
            GameUI.Initialize();
            MainMenuUI.InitializeUI();
            MainMenuUI.InitializeBasics();

            // this is achievements stuff
            // TODO: fucking do it mate
            // AchievementsUI.GetVanillaAchievementsToList();
            // AchievementsUI.AchievementsPerRow = 10;
            // AchievementsUI.InitBtns();

            #endregion

            /*TankFootprint.DecalHandler.Effect = new(GraphicsDevice)
            {
                World = Matrix.CreateRotationX(MathHelper.PiOver2) * Matrix.CreateTranslation(0, 0.05f, 0),
                View = GameView,
                Proj = GameProjection,
            };*/
            MainMenuUI.MenuState = MainMenuUI.UIState.PrimaryMenu;

            MainMenuUI.Open();
            ModLoader.LoadMods();

            if (ModLoader.IsLoadingMods) {
                MainMenuUI.MenuState = MainMenuUI.UIState.LoadingMods;
                Task.Run(async () => {
                    while (ModLoader.IsLoadingMods)
                        await Task.Delay(RuntimeData.LogicTime).ConfigureAwait(false);
                    MainMenuUI.MenuState = MainMenuUI.UIState.PrimaryMenu;
                });
            }

            ClientLog.Write("Running in directory: " + GameDirectory, RebirthLogLevel.Info);

            ClientLog.Write($"Content loaded in {s.Elapsed}.", RebirthLogLevel.Debug);
            ClientLog.Write($"DebugMode: {Debugger.IsAttached}", RebirthLogLevel.Debug);

            if (SteamworksUtils.IsInitialized) {
                ClientLog.Write($"Steam Active, username: {SteamworksUtils.MyUsername} with {SteamworksUtils.FriendsCount} friends.", RebirthLogLevel.Info);
            }

            s.Stop();

            Task.Run(() => {
                VersionChecker = new("https://github.com/RighteousRyan1/TanksRebirth", RuntimeData.GameVersion);

                if (!VersionChecker.IsOutdated) {
                    ClientLog.Write("Game is up to date.", RebirthLogLevel.Info);
                    return;
                }

                ClientLog.Write($"Game is out of date (current={RuntimeData.GameVersion}, recent={VersionChecker.GetRecentVersion()}).", RebirthLogLevel.Warn);
                ChatSystem.SendMessage($"Outdated game version detected (current={RuntimeData.GameVersion}, recent={VersionChecker.GetRecentVersion()}).", Color.Red);
                SoundPlayer.SoundError();
            });
            PlaceSecrets();

            SceneManager.GameLight.Apply(false);

            IngameConsole.PrepareForUser("cascadia");
        } catch (Exception e) when (!Debugger.IsAttached) {
            ReportError(e);
        }
    }

    static int _numUpdates = 1;
    public static int numberUpdates = 1;
    // FIXME: this method is a clusterfuck
    protected override void Update(GameTime gameTime) {
        try {
            numberUpdates = 1;

            if (InputUtils.KeyboardMouse.CurrentKey.IsKeyDown(Keys.Tab)) numberUpdates = 4;

            for (int i = 0; i < numberUpdates; i++) {
                // resets every frame regardless of state
                MouseUIHover = false;

                if (GameUI.Paused) MouseUIHover = true;
                IngameConsole.Update(gameTime);

                /*if (Debugger.IsAttached) {
                    SteamworksUtils.SetSteamStatus("balls", "inspector");
                    SteamFriends.GetFriendGamePlayed(SteamFriends.GetFriendByIndex(0, EFriendFlags.k_EFriendFlagAll), out var x);

                }*/
                /*if (InputUtils.KeyJustPressed(Keys.F11)) {
                    for (int i = 0; i < TankID.Collection.Count; i++) {
                        var parameters = AIManager.GetAIParameters(i);
                        var properties = AIManager.GetAITankProperties(i);

                        var json = JsonSerializer.Serialize(
                            new {
                                Parameters = parameters,
                                Properties = properties
                            },
                            new JsonSerializerOptions { WriteIndented = true, IncludeFields = true });

                        Directory.CreateDirectory("ai_params");
                        File.WriteAllText("ai_params/tank_" + TankID.Collection.GetKey(i) + ".json", json);
                    }
                }*/

                MouseUtils.MousePosition = new(InputUtils.KeyboardMouse.CurrentMouse.X, InputUtils.KeyboardMouse.CurrentMouse.Y);
                MouseUtils.MouseVelocity = MouseUtils.MousePosition - _mouseOld;

                // mouse/cursor IsActive logic was here before. place back if it breaks somehow

                // ensures player mouse is controlled properly... could be hacky?
                // if (Client.IsConnected()) PlayerTank.KbPlayer = NetPlay.CurrentClient.Id;
                if (Client.IsConnected()) {
                    if (PlayerTank.KbPlayer != LocalPlayers.ONLINE)
                        _offlineKbPlayer = PlayerTank.KbPlayer;
                    PlayerTank.KbPlayer = LocalPlayers.ONLINE;
                }
                else if (PlayerTank.KbPlayer == LocalPlayers.ONLINE)
                    PlayerTank.KbPlayer = _offlineKbPlayer;

                if (PlayerTank.KbPlayer > -1)
                    PlayerMice[PlayerTank.KbPlayer].Position = MouseUtils.MousePosition;
                // more hacks, more hacks. but it works
                else if (MouseNeededForUI || PlayerTank.KbPlayer < -1) {
                    var myClient = NetPlay.GetMyClientId();
                    PlayerMice[0].Position = MouseUtils.MousePosition;
                    PlayerMice[0].MouseColor = PlayerID.PlayerTankColors[myClient];
                    PlayerMice[0].TrailColor = PlayerID.PlayerTankColorsBright[myClient];
                }

                HandleLogic(gameTime);

                // runs everything queued so far. tasks queued while these run wait for the next frame
                int queuedTasks = MainThreadTasks.Count;
                while (queuedTasks-- > 0 && MainThreadTasks.TryDequeue(out var action))
                    action.Invoke();
            }

        } catch (Exception e) when (!Debugger.IsAttached) {
            ReportError(e, false, false);

            MainMenuUI.Theme.Volume = 0f;
            TankMusicSystem.PauseAll();

            SoundPlayer.SoundError();

            if (LevelEditorUI.IsActive && LevelEditorUI.loadedCampaign != null) {
                Campaign.Save(Path.Combine(SaveDirectory, "Backup", $"backup_{DateTime.Now.StringFormatCustom("_")}"), LevelEditorUI.loadedCampaign!);
            }

            IsCrashInfoVisible = true;
            RuntimeData.CrashInfo = new(e.Message, e.StackTrace ?? "No stack trace available.", e);
        }
    }
    void HandleLogic(GameTime gameTime) {

        /*if ()
        // since "connected inputs" also tracks the keyboard.
        for (int i = 1; i < PlayerMice.Count; i++) {
            var gpCur = InputUtils.GamePads[i - 1];
            var lStick = gpCur.Current.ThumbSticks.Left;

            PlayerTank.AimTargets[i] += new Vector2(lStick.X, -lStick.Y) * 10;
            ChatSystem.SendMessage(lStick);

            PlayerMice[i].Position = PlayerTank.AimTargets[i];
        }*/

        #region Non-Camera

        GraphicsSettings.UpdateFrameTiming(this);

        if (!float.IsInfinity(RuntimeData.DeltaFrames))
            RuntimeData.RunTime += RuntimeData.DeltaFrames;

        if (!IsCrashInfoVisible) {
            if (SteamworksUtils.IsInitialized)
                SteamworksUtils.Update();

            if (InputUtils.KeyJustPressed(Keys.F1)) {
                Speedrun.SpeedrunMode = !Speedrun.SpeedrunMode;
                if (Speedrun.SpeedrunMode)
                    CampaignGlobals.OnMissionStart += Speedrun.StartSpeedrun;
                else
                    CampaignGlobals.OnMissionStart -= Speedrun.StartSpeedrun;

                ChatSystem.SendMessage(Speedrun.SpeedrunMode ? "Speedrun mode on!" : "Speedrun mode off.", Speedrun.SpeedrunMode ? Color.Lime : Color.Red);
            }
            if (InputUtils.AreKeysJustPressed(Keys.RightAlt, Keys.Enter) || InputUtils.AreKeysJustPressed(Keys.LeftAlt, Keys.Enter)) {
                Graphics.IsFullScreen = !Graphics.IsFullScreen;
                Graphics.ApplyChanges();
            }

            // this should only be done once and not every frame... this is so ass lol
            for (int i = 0; i < PlayerMice.Length; i++) {
                var elem = PlayerMice[i];
                if (elem is null) continue;
                elem.IsActive = i < PlayerTank.NumLocalPlayers;
                // the cursors of the gamepads do nothing in menus
                bool useless = MouseNeededForUI ? i != Math.Max(PlayerTank.KbPlayer, 0)
                    // nor do they while nobody aims with them
                    : PlayerTank.KbPlayer != LocalPlayers.ONLINE && LocalPlayers.UsesGamepad(i) && GameHandler.AllPlayerTanks[i] is not { IsDestroyed: false, IsAimingWithGamepad: true };
                elem.IsHidden = useless || GamepadMenu.HidesCursor || !((!Modifiers.IsOn(Modifiers.POV) || GameUI.Paused || MainMenuUI.IsActive || LevelEditorUI.IsActive) && miceForceDrawOverride);
            }

            UIElement.UpdateElements();
            GameUI.UpdateButtons();

            // i have NO clue what this does i forgot
            if (UIElement.delay > 0)
                UIElement.delay--;
        }

        NetPlay.PollEvents();

        if (RuntimeData.RunTime % 60 < RuntimeData.DeltaFrames)
            Task.Run(DiscordRichPresence.Update);

        LastGameTime = gameTime;

        if (_wasActive && !IsActive)
            OnFocusLost?.Invoke(this, Window.Handle);
        if (!_wasActive && IsActive)
            OnFocusRegained?.Invoke(this, Window.Handle);

        #endregion

        // TODO: this is quite hellcode. reorganize.
        if (!IsCrashInfoVisible) {
            CameraGlobals.UpdateCamera();
        }

        if (CampaignCompleteUI.IsViewingResults)
            CampaignCompleteUI.Update();

        SubHandleLogic(gameTime);
        SoundPlayer.UpdatePositionedSounds();

        // AchievementsUI.UpdateBtns();

        //for (int i = 0; i < AchievementsUI.AchBtns.Count; i++) {
        //var ach = AchievementsUI.AchBtns[i];
        // ach.Position -= new Vector2(2000);
        //}

        //GameView = GameCamera.View;
        //GameProjection = GameCamera.Proj;

        RuntimeData.LogicTime = gameTime.ElapsedGameTime;

        RuntimeData.LogicFPS = Math.Round(1f / gameTime.ElapsedGameTime.TotalSeconds);

        RuntimeData.DeltaFrames = RuntimeData.Interp ? (!float.IsInfinity(60 / (float)RuntimeData.LogicFPS) ? 60 / (float)RuntimeData.LogicFPS : 0) : 1;
        RuntimeData.DeltaTime = (float)gameTime.ElapsedGameTime.TotalSeconds;
        _wasActive = IsActive;
        //Console.WriteLine($"{MouseUtils.MousePosition} - {_mOld}");
        _mouseOld = MouseUtils.MousePosition;
    }

    // wtf is wrong with me btw this code is ass
    private void SubHandleLogic(GameTime gameTime) {

        RuntimeData.UpdateCount++;

        GameShaders.UpdateShaders();
        LightManager.Update();

        InputUtils.PollGamepad();
        WiimoteSystem.UpdatePointer();
        InputUtils.PollKBM();
        InputUtils.Watch();
        LocalPlayers.Update(MainMenuUI.IsActive || GameUI.Paused || !CampaignGlobals.InMission, MainMenuUI.IsActive,
            MainMenuUI.IsActive && MainMenuUI.MenuState != MainMenuUI.UIState.PrimaryMenu);
        GamepadMenu.Update();
        if (MainMenuUI.IsActive && GamepadSimulator.TakeCampaign() is { } simulatedCampaign)
            MainMenuUI.PrepareGameplay(simulatedCampaign);
        if (MainMenuUI.IsActive && GamepadSimulator.TakeVersus(Settings.Versus, out bool showsRules)) {
            if (showsRules) MainMenuUI.OpenVersus();
            else MainMenuUI.TryStartVersus();
        }

        RoomScene.Update();
        RainShader.Update();

        bool shouldUpdate = Client.IsConnected() || (IsActive && !GameUI.Paused && !CampaignCompleteUI.IsViewingResults);
        if (!IsCrashInfoVisible) {
            if (shouldUpdate) {
                GameHandler.GameLoopLogic(gameTime);

                // questionable as to why it causes hella lag on game start
                // TODO: try and find out why this happens lol.
                if (float.IsFinite(RuntimeData.DeltaFrames))
                    Tank.CollisionsWorld.Step(RuntimeData.DeltaFrames);
            }
        }
        foreach (var bind in Keybind.AllKeybinds)
            bind?.Update();
    }
    public static void SaveRenderTarget(string path = "screenshot.png") {
        using var fs = new FileStream(path, FileMode.OpenOrCreate);
        GameFrameBuffer.SaveAsPng(fs, GameFrameBuffer.Width, GameFrameBuffer.Height);
        ChatSystem.SendMessage("Saved image to " + fs.Name, Color.Lime);
    }
    public static void ReportError(Exception? e, bool notifyUser = true, bool openFile = true, bool writeToLog = true) {
        if (writeToLog && e != null)
            ClientLog.Write($"Error: {e.Message}\n{e.StackTrace}", RebirthLogLevel.ErrorFatal);
        if (notifyUser) {
            var str = $"The error above is important for the developer of this game. If you are able to report it, explain how to reproduce it.";
            if (openFile)
                str += $"\nThis file was opened for your sake of helping the developer out.";
            ClientLog.Write(str, RebirthLogLevel.Info);
        }
        if (openFile)
            ProcessUtils.PathOpenQuick(ClientLog.FileName, Path.Combine(SaveDirectory, "Logs"));
    }
    public static void Quit() => Instance.Exit();
    public void PrepareGameBuffers(SpriteBatch spriteBatch) {
        // idea: have 3d resolution parameter to save performance (which also scales this down
        if (GraphicsSettings.FrameBufferNeedsRecreate(GameFrameBuffer, WindowUtils.WindowBounds.ToPoint())) {
            GameFrameBuffer?.Dispose();
            GameFrameBuffer = GraphicsSettings.CreateFrameBuffer(GraphicsDevice);

            OnResolutionChanged?.Invoke(WindowUtils.WindowWidth, WindowUtils.WindowHeight);
        }

        // TankFootprint.DecalHandler.UpdateRenderTarget();
        GraphicsDevice.SetRenderTarget(GameFrameBuffer);
        GraphicsDevice.Clear(RenderGlobals.BackBufferColor);

        LightingSystem.BeginFrame(CameraGlobals.GameView, CameraGlobals.GameProjection);

        spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, rasterizerState: RenderGlobals.DefaultRasterizer);

        // TankFootprint.PrepareRT(GraphicsDevice);
        // CameraGlobals.GameView.M13 *= 2f;
        GraphicsDevice.DepthStencilState = RenderGlobals.DefaultStencilState;

        // so the meshes that need UV wrapping will work
        GraphicsDevice.SamplerStates[0] = RenderGlobals.WrappingSampler;
        RoomScene.Render();
        CosmeticsUI.DrawMenu();
        GameHandler.RenderAll(SpriteRenderer);
        GraphicsDevice.SamplerStates[0] = RenderGlobals.ClampingSampler;

        spriteBatch.End();

        // (LightingSystem.EndFrame runs inside GameHandler.RenderAll, before the in-world UI)

        // stop drawing the regular game scene
        GraphicsDevice.SetRenderTarget(null);
    }
    protected override void Draw(GameTime gameTime) {
        PrepareAllRTs();
        DrawGameElements();

        if (gameUiDraw) {
            DrawNonInteractiveUI(gameTime);
            DrawInteractiveUI(gameTime);
        }

        IngameConsole.Draw(SpriteRenderer);
        DrawCursors();
        PreDrawBackBuffer?.Invoke(gameTime);

        RuntimeData.RenderTime = gameTime.ElapsedGameTime;
        RuntimeData.RenderFPS = Math.Round(1f / gameTime.ElapsedGameTime.TotalSeconds);

        // we only want to track frames where the game is active because if they aren't tabbed into the game, it locks to ~42fps
        if (IsActive)
            FPSTracker.Update(gameTime.ElapsedGameTime.TotalSeconds);
    }
    private static void DrawErrorScreen() {
        SpriteRenderer.Draw(TextureGlobals.Pixels[Color.White], WindowUtils.ScreenRect, Color.Blue);

        SpriteRenderer.DrawString(FontGlobals.RebirthFontLarge, ":(", new Vector2(100, 100).ToResolution(), Color.White, (Vector2.One).ToResolution());
        SpriteRenderer.DrawString(FontGlobals.RebirthFontLarge,
            "Your game ran into a problem and might need to restart. We're just" +
            "\nshowing you what's wrong, and how it might affect your game.",
            new Vector2(100, 250).ToResolution(),
            Color.White,
            (Vector2.One * 0.4f).ToResolution());
        SpriteRenderer.DrawString(FontGlobals.RebirthFontLarge, RuntimeData.CrashInfo.Reason, new Vector2(100, 500).ToResolution(), Color.White, (Vector2.One * 0.3f).ToResolution());
        SpriteRenderer.DrawString(FontGlobals.RebirthFontLarge, RuntimeData.CrashInfo.Description, new Vector2(100, 550).ToResolution(), Color.White, (Vector2.One * 0.2f).ToResolution());

        var yMsg = "Press 'Y' to proceed with closing the game.";
        var nMsg = "Press 'N' to attempt to carry on with the game.";
        SpriteRenderer.DrawString(FontGlobals.RebirthFontLarge, yMsg, WindowUtils.WindowBottomLeft + new Vector2(10, -10), Color.White, (Vector2.One * 0.2f).ToResolution(), origin: GameUtils.GetAnchor(Anchor.BottomLeft, FontGlobals.RebirthFontLarge.MeasureString(yMsg)));
        SpriteRenderer.DrawString(FontGlobals.RebirthFontLarge, nMsg, WindowUtils.WindowBottomRight + new Vector2(-10, -10), Color.White, (Vector2.One * 0.2f).ToResolution(), origin: GameUtils.GetAnchor(Anchor.BottomRight, FontGlobals.RebirthFontLarge.MeasureString(nMsg)));
        if (InputUtils.KeyJustPressed(Keys.Y)) {
            ReportError(RuntimeData.CrashInfo.Cause, true, true, false);
            Quit();
        }
        if (InputUtils.KeyJustPressed(Keys.N)) {
            IsCrashInfoVisible = false;
            TankMusicSystem.ResumeAll();
        }
    }
    public static void DrawInteractiveUI(GameTime gameTime) {
        SpriteRenderer.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, rasterizerState: RenderGlobals.DefaultRasterizer);

        // if (LevelEditorUI.Active) LevelEditorUI.Draw();
        if (CampaignCompleteUI.IsViewingResults) CampaignCompleteUI.Render(SpriteRenderer);

        if (SceneManager.timeLeft > 0) {
            SceneManager.DrawResultsMessage(SpriteRenderer);
            SceneManager.timeLeft -= RuntimeData.DeltaFrames;
        }

        // draw black before intermission graphics because we don't want to reveal the mission as it's loading
        IntermissionSystem.DrawBlack(SpriteRenderer);

        SpriteRenderer.End();

        // this method begins the spritebatch, since it's supposed to have its own
        IntermissionSystem.Draw(SpriteRenderer);

        // hardcode hell. but whatever
        if (!LevelEditorUI.IsActive && MainMenuUI.MenuState != MainMenuUI.UIState.ModsMenu) {
            ChatSystem.DrawMessages();
            ChatSystem.Update(gameTime);
        }

        SpriteRenderer.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, rasterizerState: RenderGlobals.DefaultRasterizer);

        LocalPlayersUI.Draw(SpriteRenderer);

        GameHandler.RenderUI();
        GamepadMenu.Draw(SpriteRenderer);

        if (IsCrashInfoVisible) DrawErrorScreen();

        SpriteRenderer.End();
    }
    public void DrawNonInteractiveUI(GameTime gameTime) {
        // holy balls this sucks.
        GraphicsDevice.DepthStencilState = RenderGlobals.DefaultStencilState;
        MainMenuUI.RenderModels();

        SpriteRenderer.Begin();

        MainMenuUI.Render(SpriteRenderer, gameTime);

        if (Debugger.IsAttached) {
            var font = FontGlobals.RebirthFont;
            var msg = "DEBUGGER ATTACHED";
            var measure = font.MeasureString(msg);
            SpriteRenderer.DrawString(font, msg, WindowUtils.WindowBottom, Color.Red, new Vector2(0.8f), origin: new Vector2(measure.X / 2, measure.Y));
        }

        DebugManager.DrawDebug(SpriteRenderer);
        Speedrun.DrawSpeedrunHUD(SpriteRenderer);

        var shouldSeeInfo = !MainMenuUI.IsActive && !LevelEditorUI.IsActive && !CampaignCompleteUI.IsViewingResults && gameUiDraw;
        if (shouldSeeInfo) {
            GameSceneUI.DrawAll();
        }

        if (viewFrameSimple) {
            // so much processing.............. for one fps draw.
            // this is a shit metric.
            var data = $"FPS: {RuntimeData.RenderFPS:F0}\n" +
                FormattableString.Invariant($"Time: {RuntimeData.RenderTime.TotalMilliseconds:F2}ms");
            var pos = WindowUtils.WindowBottomRight;
            var ms = Anchor.BottomRight.GetAnchor(FontGlobals.RebirthFont.MeasureString(data));
            //var pxReadPos = new Point((int)pos.X - 10, (int)pos.Y - 10);
            //var px = GameFrameBuffer.GetPixel(pxReadPos.X, pxReadPos.Y);
            // var c = ColorUtils.Invert(px);
            SpriteRenderer.DrawString(FontGlobals.RebirthFont, data, pos, Color.Gray, scale: Vector2.One, origin: ms);
        }

        // i really wish i didn't have to draw this here.
        VanillaAchievementPopupHandler.DrawPopup(SpriteRenderer);

        SpriteRenderer.End();
    }
    public void PrepareAllRTs() {
        // switch to RT, begin SB, do drawing, end SB, SetRenderTarget(null), begin SB again, draw RT, end SB

        // maybe freeze RT?

        // goofy ahh hardcode
        GaussianBlur.Prepare(GraphicsDevice, SpriteRenderer, GameFrameBuffer,
            MainMenuUI.IsActive && GameScene.UpdateAndRender && Settings.Graphics.MenuBlur ? GameShaders.BlurFactor : 0f);

        PrepareGameBuffers(SpriteRenderer);
        MainMenuUI.PrepareTextBuffers(GraphicsDevice, SpriteRenderer);

        IntermissionSystem.PrepareBuffers(GraphicsDevice, SpriteRenderer);
    }

    public static void DrawGameElements() {
        // the dynamic lighting has its own lanterns
        var shader = Modifiers.IsOn(Modifiers.LANTERN) && !MainMenuUI.IsActive && !LightingSystem.IsActive ? GameShaders.LanternShader : null;
        if (!GameScene.UpdateAndRender) shader = null;

        // stretches the blur across the entire screen, since the blur is rendered at a smaller scale
        // also this is some serious pattern matching black magic
        if (GaussianBlur.Result is { } blurred) {
            SpriteRenderer.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.LinearClamp);
            SpriteRenderer.Draw(blurred, new Rectangle(0, 0, GameFrameBuffer.Width, GameFrameBuffer.Height), Color.White);
            SpriteRenderer.End();
            return;
        }

        if (MainMenuUI.IsActive && GameScene.UpdateAndRender)
            shader = GaussianBlur.Unblurred();

        SpriteRenderer.Begin(effect: shader);
        SpriteRenderer.Draw(GameFrameBuffer, Vector2.Zero, null, Color.White, 0f, Vector2.Zero, Vector2.One, default, 0f);
        SpriteRenderer.End();
    }
    public static void DrawCursors() {
        foreach (var elem in PlayerMice) {
            elem?.Draw();
        }
    }

    static Particle _ziggy;
    static Particle _ziggyText;
    static Particle _bkCypher;
    static void PlaceSecrets() {
        // magic.
        const float SECRET_BASE_POS_X = GameScene.MIN_X - 28.5f;
        const float SECRET_BASE_POS_Y = 22;
        const float SECRET_BASE_POS_Z = -130;

        _ziggy = GameHandler.Particles.MakeParticle(new Vector3(100, 0.1f, 0), GameResources.GetGameResource<Texture2D>("Assets/textures/secret/ziggy"));
        _ziggy.Position = new Vector3(SECRET_BASE_POS_X, SECRET_BASE_POS_Y, SECRET_BASE_POS_Z);
        _ziggy.Pitch = MathHelper.Pi;
        _ziggy.Yaw = -MathHelper.PiOver2;
        _ziggy.Scale = Vector3.One * 0.3f;
        _ziggy.Additive = false;
        _ziggy.UpdateCallback = (a) => {
            _ziggy.Roll = RuntimeData.RunTime / 60 % 2 < 1 ? -MathHelper.PiOver4 / 4 : MathHelper.PiOver4 / 4;
        };

        _ziggyText = GameHandler.Particles.MakeParticle(new Vector3(100, 0.1f, 0), "Ziggy <3");
        _ziggyText.Position = new Vector3(SECRET_BASE_POS_X, SECRET_BASE_POS_Y + 20, SECRET_BASE_POS_Z - 8);
        _ziggyText.Yaw = MathHelper.PiOver2;
        _ziggyText.Roll = MathHelper.Pi;
        _ziggyText.Scale = Vector3.One * 0.3f;
        _ziggyText.Additive = false;

        _bkCypher = GameHandler.Particles.MakeParticle(new Vector3(1000, 0.1f, 0), GameResources.GetGameResource<Texture2D>("Assets/textures/secret/bk_cypher"));
        _bkCypher.Yaw = MathHelper.PiOver2 + MathHelper.PiOver4;
        _bkCypher.Roll = MathHelper.Pi;
        _bkCypher.Scale = Vector3.One * 0.65f;
        _bkCypher.Additive = false;
        _bkCypher.Position = new Vector3(1500, 1350, 149.5f);
    }
    private void TankGame_OnFocusRegained(object sender, IntPtr e) {
        if (TankMusicSystem.IsLoaded) {
            Thunder.ResumeGlobalSounds();
            TankMusicSystem.ResumeAll();
            if (MainMenuUI.IsActive)
                MainMenuUI.Theme.Resume();
            if (LevelEditorUI.IsActive)
                LevelEditorUI.Theme.Resume();
        }
    }
    private void TankGame_OnFocusLost(object sender, IntPtr e) {
        if (TankMusicSystem.IsLoaded) {
            Thunder.PauseGlobalSounds();
            TankMusicSystem.PauseAll();
            if (MainMenuUI.IsActive)
                MainMenuUI.Theme.Pause();
            if (LevelEditorUI.IsActive)
                LevelEditorUI.Theme.Pause();
        }
    }
}
