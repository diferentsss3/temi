using System;
using System.Drawing;
using LibVLCSharp.Shared;
using WF = System.Windows.Forms;

namespace LiveTheme;

/// <summary>Показывает видео на рабочем столе (за иконками) через LibVLC с аппаратным декодированием.</summary>
public sealed class WallpaperHost : IDisposable
{
    static bool _coreReady;

    LibVLC? _vlc;
    MediaPlayer? _player;
    Media? _media;
    WF.Form? _form;
    Rectangle _bounds;

    public bool IsRunning => _player != null;

    public void Start(string path, AppSettings s)
    {
        Stop();

        if (!_coreReady)
        {
            Core.Initialize();
            _coreReady = true;
        }

        var screens = WF.Screen.AllScreens;
        var scr = screens[Math.Clamp(s.Monitor, 0, screens.Length - 1)];
        _bounds = scr.Bounds;

        _form = new WF.Form
        {
            FormBorderStyle = WF.FormBorderStyle.None,
            ShowInTaskbar = false,
            StartPosition = WF.FormStartPosition.Manual,
            BackColor = Color.Black,
            Bounds = _bounds
        };
        _form.Show();

        if (!Native.AttachToDesktop(_form.Handle, _bounds))
            throw new InvalidOperationException("Не удалось прикрепить окно к рабочему столу.");

        _vlc = new LibVLC("--avcodec-hw=any", "--no-video-title-show", "--no-osd", "--quiet");
        _player = new MediaPlayer(_vlc)
        {
            Hwnd = _form.Handle,
            EnableMouseInput = false,
            EnableKeyInput = false
        };

        _media = new Media(_vlc, path, FromType.FromPath);
        _media.AddOption(":input-repeat=65535"); // бесконечный цикл

        ApplyFit(s);
        ApplyAudio(s);
        _player.Play(_media);
        ApplyAudio(s);
    }

    public void ApplyAudio(AppSettings s)
    {
        if (_player == null) return;
        _player.Mute = !s.Sound;
        _player.Volume = Math.Clamp(s.Volume, 0, 100);
    }

    public void ApplyFit(AppSettings s)
    {
        if (_player == null) return;
        _player.Scale = 0f;
        _player.CropGeometry = s.Fit == "fill" ? $"{_bounds.Width}:{_bounds.Height}" : "";
    }

    public void SetPaused(bool paused)
    {
        if (_player == null) return;
        if (paused && _player.IsPlaying) _player.SetPause(true);
        else if (!paused && !_player.IsPlaying) _player.SetPause(false);
    }

    public void Stop()
    {
        try { _player?.Stop(); } catch { }
        _media?.Dispose();
        _player?.Dispose();
        _vlc?.Dispose();
        _media = null; _player = null; _vlc = null;

        if (_form != null)
        {
            _form.Close();
            _form.Dispose();
            _form = null;
        }
    }

    public void Dispose() => Stop();
}
