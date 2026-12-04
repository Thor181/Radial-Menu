using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace RadialMenu.Media;

/// <summary>Что сейчас играет: снимок состояния медиасессии.</summary>
public sealed record MediaSnapshot(
    string Title,
    string Artist,
    string App,
    ImageSource? Thumbnail,
    TimeSpan Position,
    TimeSpan Duration,
    DateTimeOffset PositionTime,
    bool Playing,
    double Rate)
{
    /// <summary>Позиция с учётом времени, прошедшего с последнего обновления от плеера.</summary>
    public TimeSpan PositionAt(DateTimeOffset now)
    {
        var p = Position;
        if (Playing && now > PositionTime) p += (now - PositionTime) * Rate;
        if (p < TimeSpan.Zero) p = TimeSpan.Zero;
        if (Duration > TimeSpan.Zero && p > Duration) p = Duration;
        return p;
    }
}

/// <summary>
/// Следит за системными медиасессиями (GSMTC) и держит актуальный снимок того, что играет,
/// чтобы меню могло показать его мгновенно при открытии.
/// </summary>
internal sealed class MediaMonitor
{
    private readonly Dispatcher dispatcher;
    private SessionManager? manager;
    private Session? hooked;
    private bool refreshing;
    private bool refreshAgain;
    private string? thumbKey;
    private ImageSource? thumb;

    public MediaMonitor(Dispatcher dispatcher) => this.dispatcher = dispatcher;

    /// <summary>Текущий снимок; null — ничего не играет.</summary>
    public MediaSnapshot? Current { get; private set; }

    /// <summary>Снимок изменился (вызывается в потоке UI).</summary>
    public event Action? Changed;

    public async void Start()
    {
        try
        {
            manager = await SessionManager.RequestAsync();
            manager.SessionsChanged += (_, _) => Post();
            manager.CurrentSessionChanged += (_, _) => Post();
            Refresh();
        }
        catch (Exception ex)
        {
            manager = null;
            Logger.Error("Медиасессии недоступны", ex);
        }
    }

    private void Post() => dispatcher.BeginInvoke(Refresh);

    /// <summary>Перечитывает состояние. Повторные вызовы во время чтения схлопываются в одно.</summary>
    public async void Refresh()
    {
        if (manager is null) return;
        if (refreshing)
        {
            refreshAgain = true;
            return;
        }

        refreshing = true;
        try
        {
            do
            {
                refreshAgain = false;
                var snapshot = await ReadAsync(manager);
                if (snapshot != Current)
                {
                    Current = snapshot;
                    Changed?.Invoke();
                }
            } while (refreshAgain);
        }
        catch (Exception ex)
        {
            Logger.Error("Ошибка чтения медиасессии", ex);
        }
        finally
        {
            refreshing = false;
        }
    }

    private async Task<MediaSnapshot?> ReadAsync(SessionManager mgr)
    {
        var session = PickPlaying(mgr);
        Hook(session);
        if (session is null) return null;

        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var props = await session.TryGetMediaPropertiesAsync();
        string app = AppName(session.SourceAppUserModelId);
        string title = props?.Title ?? "";
        string artist = props?.Artist ?? "";
        if (string.IsNullOrEmpty(artist)) artist = props?.AlbumArtist ?? "";

        string key = $"{session.SourceAppUserModelId}\n{title}\n{artist}\n{props?.AlbumTitle}";
        if (key != thumbKey)
        {
            thumbKey = key;
            thumb = await LoadThumbnailAsync(props?.Thumbnail);
        }

        var now = DateTimeOffset.Now;
        var duration = timeline.EndTime - timeline.StartTime;
        var position = timeline.Position - timeline.StartTime;
        var updated = timeline.LastUpdatedTime;
        // Некоторые плееры не заполняют время обновления — тогда считаем позицию свежей.
        if (updated.Year < 2000 || updated > now) updated = now;

        return new MediaSnapshot(
            Title: string.IsNullOrWhiteSpace(title) ? app : title,
            Artist: artist,
            App: app,
            Thumbnail: thumb,
            Position: position,
            Duration: duration > TimeSpan.Zero ? duration : TimeSpan.Zero,
            PositionTime: updated,
            Playing: playback.PlaybackStatus == Status.Playing,
            Rate: playback.PlaybackRate is double r && r > 0 ? r : 1);
    }

    /// <summary>Текущая сессия Windows, если она играет, иначе любая играющая.</summary>
    private static Session? PickPlaying(SessionManager mgr)
    {
        var current = mgr.GetCurrentSession();
        if (IsPlaying(current)) return current;
        foreach (var s in mgr.GetSessions())
            if (IsPlaying(s)) return s;
        return null;
    }

    private static bool IsPlaying(Session? s)
    {
        if (s is null) return false;
        try
        {
            // Changing — переключение трека, карточку не прячем.
            var status = s.GetPlaybackInfo().PlaybackStatus;
            return status is Status.Playing or Status.Changing;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Подписывается на изменения выбранной сессии (и отписывается от прежней).</summary>
    private void Hook(Session? session)
    {
        if (ReferenceEquals(hooked, session)) return;
        if (hooked is not null)
        {
            hooked.MediaPropertiesChanged -= OnMediaProperties;
            hooked.PlaybackInfoChanged -= OnPlaybackInfo;
            hooked.TimelinePropertiesChanged -= OnTimeline;
        }
        hooked = session;
        if (session is not null)
        {
            session.MediaPropertiesChanged += OnMediaProperties;
            session.PlaybackInfoChanged += OnPlaybackInfo;
            session.TimelinePropertiesChanged += OnTimeline;
        }
    }

    private void OnMediaProperties(Session s, MediaPropertiesChangedEventArgs e) => Post();
    private void OnPlaybackInfo(Session s, PlaybackInfoChangedEventArgs e) => Post();
    private void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => Post();

    private static async Task<ImageSource?> LoadThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference? reference)
    {
        if (reference is null) return null;
        try
        {
            using var winStream = await reference.OpenReadAsync();
            using var src = winStream.AsStreamForRead();
            var ms = new MemoryStream();
            await src.CopyToAsync(ms);
            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            Logger.Error("Не удалось загрузить обложку", ex);
            return null;
        }
    }

    /// <summary>Человекочитаемое имя приложения по его AUMID ("Spotify.exe", "Microsoft.ZuneMusic_…!Microsoft.ZuneMusic").</summary>
    private static string AppName(string? aumid)
    {
        if (string.IsNullOrEmpty(aumid)) return "";
        try
        {
            var info = Windows.ApplicationModel.AppInfo.GetFromAppUserModelId(aumid);
            var name = info?.DisplayInfo?.DisplayName;
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch
        {
            // Обычные Win32-программы не зарегистрированы как пакеты — разбираем строку сами.
        }

        string s = aumid;
        int bang = s.LastIndexOf('!');
        if (bang >= 0) s = s[(bang + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        int dot = s.LastIndexOf('.');
        if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : aumid;
    }
}
