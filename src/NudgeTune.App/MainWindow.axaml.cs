using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NudgeTune.Core;
using NudgeTune.Core.Analysis;
using NudgeTune.Core.Mpv;

namespace NudgeTune.App;

public partial class MainWindow : Window
{
    static readonly string[] Extensions = ["mp3", "mp4", "m4a", "wav", "flac", "ogg", "mkv", "webm", "mov", "aac", "opus"];

    readonly PlayerEngine engine;
    readonly FileProfileStore profiles = new(FileProfileStore.DefaultPath());
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly Playlist playlist = new();
    PitchEstimate? estimate;
    bool busy;   // esportazione o analisi in corso
    bool advancing;   // true finché non è partito il brano successivo (evita doppi avanzamenti a fine brano)
    string? profileKey, currentPath;
    bool seeking, updating;
    double bypassBackup = double.NaN;   // correzione (cent) prima di "Backspace = originale"

    public MainWindow()
    {
        InitializeComponent();
        try { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://NudgeTune/Assets/icon.png"))); } catch { /* icona non presente: si usa quella di default */ }
        ApplyLanguage();
        engine = new PlayerEngine(new Dictionary<string, string> { ["vo"] = "libmpv" });
        Video.Engine = engine;
                engine.FileLoaded += () => Dispatcher.UIThread.Post(OnFileLoaded);

        OpenBtn.Click += async (_, _) => await PickFile();
        PlayBtn.Click += (_, _) => TogglePlay();
        BackBtn.Click += (_, _) => engine.SeekRelative(-5);
        FwdBtn.Click += (_, _) => engine.SeekRelative(5);
        Vol.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) engine.Volume = Vol.Value; };
        CorrBox.ValueChanged += (_, _) => OnPitchEdited(save: true);
        RefHz.ValueChanged += (_, _) => OnPitchEdited(save: false);
        Pre415.Click += (_, _) => ApplyPreset(415); Pre430.Click += (_, _) => ApplyPreset(430); Pre392.Click += (_, _) => ApplyPreset(392);
        PreZero.Click += (_, _) => { bypassBackup = double.NaN; CorrBox.Value = 0; };
        CoarseDown.Click += (_, _) => NudgeCorrection(-CoarseStep); CoarseUp.Click += (_, _) => NudgeCorrection(CoarseStep);
        FineDown.Click += (_, _) => NudgeCorrection(-1); FineUp.Click += (_, _) => NudgeCorrection(1);
        PreHzBtn.Click += (_, _) => ApplyPreset((double)(PreHz.Value ?? 420m));
        PlApplyAll.Click += async (_, _) => await ApplyCorrectionToPlaylist();
        TempoSlider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OnTempoSliderChanged(); };
        TempoReset.Click += (_, _) => TempoSlider.Value = 100;
        ModeVari.IsCheckedChanged += (_, _) => OnModeChanged();
        ModeKeep.IsCheckedChanged += (_, _) => OnModeChanged();
        Seek.AddHandler(PointerPressedEvent, (_, _) => seeking = true, RoutingStrategies.Tunnel);
        Seek.AddHandler(PointerReleasedEvent, (_, _) => { engine.SeekAbsolute(Seek.Value * Math.Max(engine.Duration, 0.001)); seeking = false; }, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DropEvent, OnDrop);

        LoopABtn.Click += (_, _) => SetLoopPoint(a: true);
        LoopBBtn.Click += (_, _) => SetLoopPoint(a: false);
        LoopClearBtn.Click += (_, _) => ClearLoop();
        ExportBtn.Click += async (_, _) => await ExportCurrent();
        EstBtn.Click += async (_, _) => await EstimateAsync();
        EstUse.Click += (_, _) => { if (estimate != null) { bypassBackup = double.NaN; CorrBox.Value = (decimal)Math.Clamp(PitchMath.SnapCents(PitchMath.Cents(estimate.A4Hz, Ref)), -1200, 1200); } };
        PlAddFiles.Click += async (_, _) => await AddFilesDialog();
        PlAddFolder.Click += async (_, _) => await AddFolderDialog();
        PlUp.Click += (_, _) => MoveSelected(-1);
        PlDown.Click += (_, _) => MoveSelected(1);
        PlRemove.Click += (_, _) => { int i = PlList.SelectedIndex; if (i >= 0) { playlist.Remove(i); RefreshPlaylist(Math.Min(i, playlist.Count - 1)); } };
        PlClear.Click += (_, _) => { playlist.Clear(); RefreshPlaylist(-1); };
        PlPrev.Click += (_, _) => GoPrevious();
        PlNext.Click += (_, _) => GoNext();
        PlShuffle.IsCheckedChanged += (_, _) => playlist.Shuffle = PlShuffle.IsChecked == true;
        PlRepeat.Click += (_, _) => CycleRepeat();
        PlSave.Click += async (_, _) => await SavePlaylistDialog();
        PlLoad.Click += async (_, _) => await LoadPlaylistDialog();
        PlList.DoubleTapped += (_, _) => { if (PlList.SelectedIndex >= 0) PlayIndex(PlList.SelectedIndex); };

        FillDevices();
        LoadSettings();
        OnModeChanged();   // stato iniziale di slider velocità e etichette
        UpdatePitchLabels();
        timer.Tick += (_, _) => Tick();
        timer.Start();
        Closed += (_, _) => { SaveSettings(); SavePlaylistAuto(); timer.Stop(); engine.Dispose(); };
        Opened += (_, _) =>
        {
            if (Program.Args.Length > 0) AddPaths(Program.Args, playFirstIfIdle: true);   // da riga di comando / "Apri con…"
            else LoadPlaylistAuto();                                                      // altrimenti si ritrova la playlist dell'ultima volta
        };
    }

    string RepeatText() => playlist.Repeat switch
    {
        RepeatMode.All => L.T("Ripeti: tutti", "Repeat: all"),
        RepeatMode.One => L.T("Ripeti: uno", "Repeat: one"),
        _ => L.T("Ripeti: no", "Repeat: off"),
    };

    /// <summary>Il pulsante "ripeti" è solo un'icona: lo stato si legge dal disegno (spento = attenuato, uno = con la cifra 1) e dal suggerimento.</summary>
    void UpdateRepeatButton()
    {
        if (this.TryFindResource(playlist.Repeat == RepeatMode.One ? "IconRepeatOne" : "IconRepeat", ActualThemeVariant, out var g) && g is Avalonia.Media.Geometry geo) RepeatIcon.Data = geo;
        RepeatIcon.Opacity = playlist.Repeat == RepeatMode.Off ? 0.45 : 1.0;
        ToolTip.SetTip(PlRepeat, RepeatText() + L.T(" (clic per cambiare)", " (click to change)"));
    }

    /// <summary>Testi fissi dell'interfaccia nella lingua scelta (vedi <see cref="L"/>).</summary>
    void ApplyLanguage()
    {
        TitleText.Text = L.T("Trascina qui un file audio o video", "Drop an audio or video file here");
        OpenBtn.Content = L.T("Apri…", "Open…");
        ToolTip.SetTip(OpenBtn, L.T("Apre uno o più file sostituendo la playlist", "Open one or more files, replacing the playlist"));
        PlayBtn.Content = "▶ Play";
        VolLabel.Text = "Volume"; OutLabel.Text = L.T("Uscita", "Output");
        LoopLabel.Text = "Loop";
        ToolTip.SetTip(LoopABtn, L.T("Imposta l'inizio del loop (tasto A)", "Set loop start (key A)"));
        ToolTip.SetTip(LoopBBtn, L.T("Imposta la fine del loop (tasto B)", "Set loop end (key B)"));
        ToolTip.SetTip(LoopClearBtn, L.T("Annulla il loop (tasto L)", "Clear loop (key L)"));
        SrcLabel.Text = L.T("Correzione (cent)", "Correction (cents)");
        var plusHint = L.T("+ = più acuto, − = più grave", "+ = higher pitch, − = lower pitch");
        ToolTip.SetTip(CorrBox, plusHint); ToolTip.SetTip(SrcLabel, plusHint);
        DstLabel.Text = L.T("Il mio La (Hz)", "My A4 (Hz)");
        ToolTip.SetTip(RefHz, L.T("Il La del tuo strumento: serve alla stima automatica e ai preset, non cambia il suono", "Your instrument's A4: used by auto-detect and the presets, it does not change the sound"));
        foreach (var (b, hz) in new[] { (Pre415, 415), (Pre430, 430), (Pre392, 392) })
            ToolTip.SetTip(b, L.T($"Registrazione con La = {hz} Hz: porta al tuo La", $"Recording tuned A = {hz} Hz: bring it to your A4"));
        ToolTip.SetTip(PreZero, L.T("Nessuna correzione", "No correction"));
        PreHzLabel.Text = L.T("La del file (Hz)", "File's A (Hz)"); PreHzBtn.Content = L.T("Imposta", "Set");
        ToolTip.SetTip(PreHzBtn, L.T("Per qualsiasi diapason storico (es. 420): imposta la correzione che porta quel La al tuo", "For any historical pitch (e.g. 420): sets the correction that brings that A to yours"));
        ToolTip.SetTip(PlApplyAll, L.T("Imposta la correzione attuale su tutti i brani della playlist (modalità e velocità di ciascuno restano)", "Set the current correction on every track in the playlist (each track keeps its own mode and speed)"));
        EstBtn.Content = L.T("Stima automatica", "Auto-detect"); EstUse.Content = L.T("Usa", "Use");
        SpeedLabel.Text = L.T("Velocità", "Speed");
        ModeVari.Content = L.T("Varispeed (qualità massima)", "Varispeed (best quality)");
        ModeKeep.Content = L.T("Rubber Band (velocità libera)", "Rubber Band (free speed)");
        ExportBtn.Content = L.T("Esporta copia corretta…", "Export corrected copy…");
        ToolTip.SetTip(ExportBtn, L.T("Salva una copia del brano con il diapason (e la velocità) impostati", "Save a copy of the track with the current pitch (and speed) applied"));
        HintText.Text = L.T(
            "↑/↓ ±1 cent · Shift+↑/↓ ±0,1 cent · Ctrl+↑/↓ ±1 semitono · Backspace = originale (alterna) · Spazio = play/pausa · ←/→ ±5 s · A/B/L loop · PagSu/PagGiù brano prec./succ. · −/+ velocità ±5 % (Shift 1 %) · 0 = 100 %",
            "↑/↓ ±1 cent · Shift+↑/↓ ±0.1 cent · Ctrl+↑/↓ ±1 semitone · Backspace = original (toggle) · Space = play/pause · ←/→ ±5 s · A/B/L loop · PgUp/PgDn prev/next track · −/+ speed ±5 % (Shift 1 %) · 0 = 100 %");
        ToolTip.SetTip(PlAddFiles, L.T("Aggiungi file…", "Add files…")); ToolTip.SetTip(PlAddFolder, L.T("Aggiungi cartella (anche sottocartelle)…", "Add folder (including subfolders)…"));
        ToolTip.SetTip(PlUp, L.T("Sposta su", "Move up")); ToolTip.SetTip(PlDown, L.T("Sposta giù", "Move down"));
        ToolTip.SetTip(PlRemove, L.T("Rimuovi il brano selezionato", "Remove the selected track")); ToolTip.SetTip(PlClear, L.T("Svuota la playlist", "Clear the playlist"));
        ToolTip.SetTip(PlPrev, L.T("Precedente (PagSu)", "Previous (PgUp)")); ToolTip.SetTip(PlNext, L.T("Successivo (PagGiù)", "Next (PgDn)"));
        ToolTip.SetTip(PlShuffle, L.T("Ordine casuale", "Shuffle")); UpdateRepeatButton();
        ToolTip.SetTip(PlSave, L.T("Salva playlist con le correzioni…", "Save playlist with corrections…")); ToolTip.SetTip(PlLoad, L.T("Carica playlist…", "Load playlist…"));
    }

    // ---------- file ----------
    async Task PickFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L.T("Apri file audio/video (sostituisce la playlist)", "Open audio/video files (replaces the playlist)"),
            AllowMultiple = true,
            FileTypeFilter = [MediaFilter(), FilePickerFileTypes.All]
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count == 0) return;
        playlist.Clear();
        AddPaths(paths, playFirstIfIdle: true);
    }

    static FilePickerFileType MediaFilter() => new(L.T("Audio e video", "Audio and video")) { Patterns = Playlist.MediaExtensions.Select(e => "*." + e).ToList() };

    void OnDrop(object? sender, DragEventArgs e)
    {
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths is { Count: > 0 }) AddPaths(paths, playFirstIfIdle: true);   // si accoda; parte da solo solo se non sta suonando nulla
    }

    // ---------- loop A–B ----------
    void SetLoopPoint(bool a)
    {
        if (currentPath == null) return;
        try { if (a) engine.SetLoopA(engine.Position); else engine.SetLoopB(engine.Position); } catch (MpvException) { }
    }

    void ClearLoop() { try { engine.ClearLoop(); } catch (MpvException) { } LoopText.Text = ""; }

    void UpdateLoopText()
    {
        var a = engine.LoopA; var b = engine.LoopB;
        LoopText.Text = a == null && b == null ? "" : $"{(a != null ? "A " + Fmt(a.Value) : "A –")}  {(b != null ? "B " + Fmt(b.Value) : "B –")}";
    }

    // ---------- esporta ----------
    async Task ExportCurrent()
    {
        if (currentPath == null || busy) return;
        if (Exporter.FindFfmpeg() == null)
        {
            StatusText.Text = L.T("Per esportare serve ffmpeg: copia ffmpeg", "Exporting needs ffmpeg: copy ffmpeg") + (OperatingSystem.IsWindows() ? ".exe" : "") + L.T(" nella cartella del programma o installalo.", " next to the program or install it.");
            return;
        }
        var opts = new ExportOptions(SrcEquivalent, Ref, ModeKeep.IsChecked == true ? PitchMode.KeepTempo : PitchMode.Varispeed, TempoSlider.Value / 100.0);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L.T("Esporta con il diapason corretto", "Export with corrected pitch"),
            SuggestedFileName = Exporter.SuggestedName(currentPath, opts),
            FileTypeChoices = Exporter.OutputExtensions.Select(e => new FilePickerFileType(e.ToUpperInvariant()) { Patterns = ["*." + e] }).ToList(),
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is not { } outPath) return;
        busy = true; ExportBtn.IsEnabled = EstBtn.IsEnabled = false;
        try
        {
            StatusText.Text = L.T("Esporto… 0 %", "Exporting… 0 %");
            await Exporter.ExportAsync(currentPath, outPath, opts, new Progress<double>(p => StatusText.Text = L.T($"Esporto… {p * 100:0} %", $"Exporting… {p * 100:0} %")));
            StatusText.Text = L.T($"Esportato: {outPath}", $"Exported: {outPath}");
        }
        catch (Exception ex) { StatusText.Text = L.T("Esportazione non riuscita: ", "Export failed: ") + ex.Message; }
        finally { busy = false; ExportBtn.IsEnabled = EstBtn.IsEnabled = true; }
    }

    // ---------- stima del diapason ----------
    async Task EstimateAsync()
    {
        if (currentPath == null) { StatusText.Text = L.T("Apri prima un file da analizzare.", "Open a file to analyze first."); return; }
        if (busy) return;
        busy = true; ExportBtn.IsEnabled = EstBtn.IsEnabled = false; EstUse.IsVisible = false; estimate = null; EstText.Text = "";
        try
        {
            var path = currentPath;
            StatusText.Text = L.T("Analisi… 0 %", "Analyzing… 0 %");
            var samples = await AudioDecoder.DecodeMonoAsync(path, 22050, 600, new Progress<double>(p => StatusText.Text = L.T($"Analisi… {p * 50:0} %", $"Analyzing… {p * 50:0} %")));
            var est = await Task.Run(() => PitchEstimator.Estimate(samples, 22050, new Progress<double>(p => Dispatcher.UIThread.Post(() => StatusText.Text = L.T($"Analisi… {50 + p * 50:0} %", $"Analyzing… {50 + p * 50:0} %")))));
            if (path != currentPath) return;   // nel frattempo è partito un altro brano
            estimate = est;
            EstText.Text = est.IsReliable
                ? string.Format(L.Culture, L.T("Stimato: {0:0.0} Hz ({1:+0.0;−0.0;0.0} cent da 440) · affidabilità {2:0} %", "Estimated: {0:0.0} Hz ({1:+0.0;−0.0;0.0} cents from 440) · reliability {2:0} %"), est.A4Hz, est.DeviationCents, est.Confidence * 100)
                : string.Format(L.Culture, L.T("Stima poco affidabile ({0:0.0} Hz, {1:0} %): pochi suoni intonati o strumento non temperato.", "Unreliable estimate ({0:0.0} Hz, {1:0} %): little tuned sound, or a non-tempered instrument."), est.A4Hz, est.Confidence * 100);
            EstUse.IsVisible = est.IsReliable;
            StatusText.Text = "";
        }
        catch (Exception ex) { StatusText.Text = L.T("Analisi non riuscita: ", "Analysis failed: ") + ex.Message; }
        finally { busy = false; ExportBtn.IsEnabled = EstBtn.IsEnabled = true; }
    }

    // ---------- playlist ----------
    void AddPaths(IEnumerable<string> paths, bool playFirstIfIdle)
    {
        var tracks = Playlist.ExpandPaths(paths);
        if (tracks.Count == 0) return;
        int first = playlist.Count;
        playlist.Add(tracks);
        if (playFirstIfIdle && playlist.Current < 0) PlayIndex(first); else RefreshPlaylist();
    }

    void PlayIndex(int index)
    {
        if (index < 0 || index >= playlist.Count) return;
        playlist.SetCurrent(index);
        advancing = true;
        OpenFile(playlist.Items[index]);
        RefreshPlaylist(index);
    }

    void GoNext() { int n = playlist.MoveNext(); if (n >= 0) { advancing = true; OpenFile(playlist.Items[n]); RefreshPlaylist(n); } }

    void GoPrevious()
    {
        if (engine.Position > 3) { engine.SeekAbsolute(0); return; }   // come nei lettori classici: prima riparte, poi torna indietro
        int p = playlist.MovePrevious();
        if (p >= 0) { advancing = true; OpenFile(playlist.Items[p]); RefreshPlaylist(p); }
    }

    void MoveSelected(int delta)
    {
        int i = PlList.SelectedIndex; if (i < 0) return;
        RefreshPlaylist(playlist.Move(i, delta));
    }

    void CycleRepeat()
    {
        playlist.Repeat = playlist.Repeat switch { RepeatMode.Off => RepeatMode.All, RepeatMode.All => RepeatMode.One, _ => RepeatMode.Off };
        UpdateRepeatButton();
    }

    void RefreshPlaylist(int? select = null)
    {
        int sel = select ?? PlList.SelectedIndex;
        PlList.ItemsSource = playlist.Items.Select((p, i) => $"{(i == playlist.Current ? "▶" : " ")} {i + 1:00}  {Path.GetFileNameWithoutExtension(p)}").ToList();
        PlList.SelectedIndex = sel >= 0 && sel < playlist.Count ? sel : -1;
        PlTitle.Text = playlist.Count == 0 ? "Playlist" : $"Playlist ({playlist.Count})";
    }

    async Task AddFilesDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L.T("Aggiungi alla playlist", "Add to playlist"), AllowMultiple = true, FileTypeFilter = [MediaFilter(), FilePickerFileTypes.All] });
        AddPaths(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList(), playFirstIfIdle: true);
    }

    async Task AddFolderDialog()
    {
        var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Aggiungi cartella (anche sottocartelle)", "Add folder (including subfolders)"), AllowMultiple = true });
        AddPaths(dirs.Select(f => f.TryGetLocalPath()).OfType<string>().ToList(), playFirstIfIdle: true);
    }

    async Task SavePlaylistDialog()
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        { Title = L.T("Salva playlist", "Save playlist"), DefaultExtension = "m3u", SuggestedFileName = "playlist.m3u", FileTypeChoices = [new FilePickerFileType("Playlist M3U") { Patterns = ["*.m3u", "*.m3u8"] }] });
        if (f?.TryGetLocalPath() is not { } path) return;
        var cur = playlist.Current >= 0 ? playlist.Items[playlist.Current] : null;
        var live = new TrackSettings(Cents, ModeKeep.IsChecked == true ? "keep" : "vari", Math.Round(TempoSlider.Value));   // il brano in ascolto: valori attuali
        int withSettings = 0; double refHz = Ref;
        try
        {
            await Task.Run(() => playlist.SaveM3u(path, p =>
            {
                var s = p == cur && double.IsNaN(bypassBackup) ? live : profiles.SettingsFor(p, refHz);
                if (s is { IsEmpty: false }) withSettings++;
                return s;
            }));
            StatusText.Text = L.T($"Playlist salvata: {playlist.Count} brani, {withSettings} con correzione.", $"Playlist saved: {playlist.Count} tracks, {withSettings} with a correction.")
                + (withSettings < playlist.Count ? L.T(" Gli altri ereditano la correzione del brano precedente: usa «Correzione a tutti» per fissarla.", " The rest inherit the previous track's correction: use “Correction to all” to fix it.") : "");
        }
        catch (Exception ex) { StatusText.Text = L.T("Salvataggio non riuscito: ", "Save failed: ") + ex.Message; }
    }

    async Task LoadPlaylistDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        { Title = L.T("Carica playlist", "Load playlist"), AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("Playlist M3U") { Patterns = ["*.m3u", "*.m3u8"] }] });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        List<PlaylistEntry> entries;
        try { entries = await Task.Run(() => Playlist.LoadM3uEntries(path)); }
        catch (Exception ex) { StatusText.Text = L.T("Caricamento non riuscito: ", "Load failed: ") + ex.Message; return; }
        int n = await Task.Run(() => profiles.Import(entries));   // le correzioni del file diventano quelle di ciascun brano
        playlist.Clear();
        AddPaths(entries.Select(e => e.Path).ToList(), playFirstIfIdle: true);
        StatusText.Text = L.T($"Playlist caricata: {entries.Count} brani, {n} con correzione.", $"Playlist loaded: {entries.Count} tracks, {n} with a correction.");
    }

    async Task ApplyCorrectionToPlaylist()
    {
        if (playlist.Count == 0) { StatusText.Text = L.T("La playlist è vuota.", "The playlist is empty."); return; }
        double c = Cents; var paths = playlist.Items.ToList();
        int n = await Task.Run(() => profiles.ApplyCorrection(paths, c));
        StatusText.Text = L.T($"Correzione {c:+0.0;−0.0;0.0} cent impostata su {n} brani.", $"Correction {c:+0.0;−0.0;0.0} cents set on {n} tracks.");
    }

    static string AutoPlaylistPath => FileProfileStore.DefaultPath("playlist.m3u");
    void SavePlaylistAuto() { try { if (playlist.Count > 0) playlist.SaveM3u(AutoPlaylistPath); else File.Delete(AutoPlaylistPath); } catch { } }
    void LoadPlaylistAuto()
    {
        try { if (File.Exists(AutoPlaylistPath)) { playlist.Add(Playlist.LoadM3u(AutoPlaylistPath)); RefreshPlaylist(); } } catch { }
    }

    async void OpenFile(string path)
    {
        // mpv con vo=libmpv deve avere già il contesto di rendering quando carica il file, altrimenti scarta il video
        await Task.WhenAny(Video.ContextReady, Task.Delay(3000));
        estimate = null; EstText.Text = ""; EstUse.IsVisible = false; LoopText.Text = "";
        bool hadPrevious = currentPath != null;
        currentPath = path;
        try { profileKey = FileProfileStore.KeyFor(path); } catch { profileKey = null; }
        var prof = profileKey == null ? null : profiles.Get(profileKey);
        // file già visto: correzione ritrovata. File nuovo: si tiene la correzione del brano precedente (stesso concerto, stesso piano);
        // se è il primo brano non c'è nessuna correzione.
        double carry = !double.IsNaN(bypassBackup) ? bypassBackup : hadPrevious ? Cents : 0.0;
        bypassBackup = double.NaN;
        updating = true;
        CorrBox.Value = (decimal)(prof?.Cents(Ref) ?? carry);
        updating = false;
        if (prof?.Mode is { } m)   // modalità e velocità memorizzate per questo brano; altrimenti restano quelle in uso
        {
            updating = true;
            if (m == "keep") { ModeKeep.IsChecked = true; TempoSlider.Value = Math.Clamp(prof.SpeedPercent ?? 100, TempoSlider.Minimum, TempoSlider.Maximum); }
            else { ModeVari.IsChecked = true; TempoSlider.Value = 100; }
            updating = false;
        }
        lastSavedSpeed = Math.Round(TempoSlider.Value);
        engine.SetMode(ModeKeep.IsChecked == true ? PitchMode.KeepTempo : PitchMode.Varispeed);
        engine.SetPitch(SrcEquivalent, Ref);
        engine.SetTempo(ModeKeep.IsChecked == true ? TempoSlider.Value / 100.0 : 1.0);
        engine.Open(path);
        TitleText.Text = Path.GetFileName(path);
        PlayBtn.Content = L.T("⏸ Pausa", "⏸ Pause");
        Title = $"NudgeTune — {Path.GetFileName(path)}";
        UpdatePitchLabels();
    }

    void OnFileLoaded()
    {
        advancing = false;
        try { engine.ClearLoop(); } catch (MpvException) { }   // il loop vale per il brano in corso
        bool hasVideo = engine.Get("vid") is { } v && v != "no" && engine.Get("video-format") != null;
        PlaceholderBg.IsVisible = Placeholder.IsVisible = !hasVideo;   // il controllo GL resta sempre attivo: mpv (vo=libmpv) aspetta il suo contesto
    }

    // ---------- diapason ----------
    /// <summary>Correzione di intonazione in cent (positiva = più acuto): l'unico parametro che l'utente governa.</summary>
    double Cents => (double)(CorrBox.Value ?? 0m);
    /// <summary>Il La dello strumento: non cambia il suono, serve a stima, preset e visualizzazione in Hz.</summary>
    double Ref => (double)(RefHz.Value ?? 440m);
    /// <summary>Diapason della registrazione equivalente alla correzione (il motore lavora ancora con sorgente/riferimento).</summary>
    double SrcEquivalent => PitchMath.SourceHzFor(Cents, Ref);

    void OnPitchEdited(bool save)
    {
        if (updating) return;
        UpdatePitchLabels();
        engine.SetPitch(SrcEquivalent, Ref);
        if (save && profileKey != null && double.IsNaN(bypassBackup)) profiles.Set(profileKey, Cents, currentPath);   // in bypass non si memorizza
    }

    /// <summary>Modalità e velocità si ricordano per brano, come la correzione (e finiscono nel file playlist).</summary>
    void SaveTrackMode()
    {
        if (updating || profileKey == null || !double.IsNaN(bypassBackup)) return;
        bool keep = ModeKeep.IsChecked == true;
        profiles.Put(profileKey, new TrackSettings(Cents, keep ? "keep" : "vari", keep ? Math.Round(TempoSlider.Value) : 100), currentPath);
    }

    void OnModeChanged()
    {
        bool keep = ModeKeep.IsChecked == true;
        engine.SetMode(keep ? PitchMode.KeepTempo : PitchMode.Varispeed);
        TempoSlider.IsEnabled = TempoReset.IsEnabled = keep;
        if (!keep) { TempoSlider.Value = 100; engine.SetTempo(1.0); }   // varispeed puro: la velocità è sempre quella originale
        else engine.SetTempo(TempoSlider.Value / 100.0);
        UpdatePitchLabels();
        SaveTrackMode();
    }

    void OnTempoSliderChanged()
    {
        double pct = Math.Round(TempoSlider.Value);
        TempoValue.Text = $"{pct:0} %";
        if (!updating) engine.SetTempo(pct / 100.0);
        UpdatePitchLabels();
        if (!updating && pct != lastSavedSpeed) { lastSavedSpeed = pct; SaveTrackMode(); }
    }
    double lastSavedSpeed = 100;

    /// <summary>Tasti −/+/0: cambiano la velocità; se si è in varispeed puro passano (una volta) a Rubber Band.</summary>
    void NudgeTempo(double deltaPercent, bool reset = false)
    {
        if (ModeKeep.IsChecked != true) { if (reset) return; ModeKeep.IsChecked = true; }   // cambio di modalità esplicito e visibile
        TempoSlider.Value = reset ? 100 : Math.Clamp(Math.Round(TempoSlider.Value) + deltaPercent, TempoSlider.Minimum, TempoSlider.Maximum);
    }

    void UpdatePitchLabels()
    {
        ToolTip.SetTip(CoarseDown, L.T($"Più grave di 1 Hz sul tuo La (≈ {CoarseStep:0.0} cent); tieni premuto per ripetere", $"Lower by 1 Hz at your A4 (≈ {CoarseStep:0.0} cents); hold to repeat"));
        ToolTip.SetTip(CoarseUp, L.T($"Più acuto di 1 Hz sul tuo La (≈ {CoarseStep:0.0} cent); tieni premuto per ripetere", $"Higher by 1 Hz at your A4 (≈ {CoarseStep:0.0} cents); hold to repeat"));
        ToolTip.SetTip(FineDown, L.T("Più grave di 1 cent; tieni premuto per ripetere", "Lower by 1 cent; hold to repeat"));
        ToolTip.SetTip(FineUp, L.T("Più acuto di 1 cent; tieni premuto per ripetere", "Higher by 1 cent; hold to repeat"));
        double tempo = (PitchMath.RatioFromCents(Cents) - 1.0) * 100.0;
        CentsText.Text = string.Format(L.Culture, L.T("= file con La {0:0.0} Hz → {1:0.0} Hz", "= file tuned A {0:0.0} Hz → {1:0.0} Hz"), SrcEquivalent, Ref);
        TempoText.Text = ModeKeep.IsChecked == true ? L.T("tempo libero", "free speed") : string.Format(L.Culture, "tempo {0:+0.00;−0.00;0.00} %", tempo);
    }

    /// <summary>Passo "grosso": 1 Hz sul La dello strumento, espresso in cent (≈ 3,9 a 440).</summary>
    double CoarseStep => PitchMath.SnapCents(PitchMath.CentsForHz(Ref));

    void NudgeCorrection(double deltaCents)
    {
        var v = PitchMath.SnapCents(Cents + deltaCents);
        bypassBackup = double.NaN;   // uscendo dal bypass il nuovo valore va salvato
        CorrBox.Value = (decimal)Math.Clamp(v, -1200, 1200);
    }

    /// <summary>Preset per repertori a diapason noto: porta un La a <paramref name="recordingHz"/> sul La dello strumento.</summary>
    void ApplyPreset(double recordingHz)
    {
        bypassBackup = double.NaN;
        CorrBox.Value = (decimal)Math.Clamp(PitchMath.SnapCents(PitchMath.Cents(recordingHz, Ref)), -1200, 1200);
    }

    void ToggleBypass()
    {
        if (double.IsNaN(bypassBackup)) { bypassBackup = Cents; CorrBox.Value = 0; }   // audio originale, senza correzione
        else { CorrBox.Value = (decimal)bypassBackup; bypassBackup = double.NaN; }
    }

    // ---------- trasporto / tasti ----------
    void TogglePlay() { engine.TogglePause(); }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox)   // si sta scrivendo in un campo: Invio/Esc restituiscono il focus alla finestra
        {
            if (e.Key is Key.Enter or Key.Escape) { Focus(); e.Handled = true; }
            else if (e.Key == Key.Space) { TogglePlay(); e.Handled = true; }   // nei campi numerici lo spazio non serve a scrivere: resta play/pausa
            return;
        }
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        // con il focus nella playlist le frecce scorrono i brani; Ctrl+frecce cambiano comunque la correzione
        if (e.Key is Key.Up or Key.Down && !ctrl && e.Source is ListBox or ListBoxItem) return;
        double step = ctrl ? 100 : shift ? 0.1 : 1.0;
        switch (e.Key)
        {
            case Key.Up: NudgeCorrection(step); break;
            case Key.Down: NudgeCorrection(-step); break;
            case Key.Back: ToggleBypass(); break;
            case Key.OemPlus or Key.Add: NudgeTempo(shift ? 1 : 5); break;
            case Key.OemMinus or Key.Subtract: NudgeTempo(shift ? -1 : -5); break;
            case Key.D0 or Key.NumPad0: NudgeTempo(0, reset: true); break;
            case Key.Space: TogglePlay(); break;
            case Key.A: SetLoopPoint(a: true); break;
            case Key.B: SetLoopPoint(a: false); break;
            case Key.L: ClearLoop(); break;
            case Key.PageDown: GoNext(); break;
            case Key.PageUp: GoPrevious(); break;
            case Key.Enter when e.Source is ListBoxItem && PlList.SelectedIndex >= 0: PlayIndex(PlList.SelectedIndex); break;
            case Key.Delete when e.Source is ListBoxItem && PlList.SelectedIndex >= 0: { int i = PlList.SelectedIndex; playlist.Remove(i); RefreshPlaylist(Math.Min(i, playlist.Count - 1)); break; }
            case Key.Left: engine.SeekRelative(-5); break;
            case Key.Right: engine.SeekRelative(5); break;
            default: return;
        }
        e.Handled = true;
    }

    void Tick()
    {
        double pos = engine.Position, dur = engine.Duration;
        PosText.Text = Fmt(pos); DurText.Text = Fmt(dur);
        if (currentPath != null) PlayBtn.Content = engine.Paused || engine.Get("eof-reached") == "yes" ? "▶ Play" : L.T("⏸ Pausa", "⏸ Pause");   // sempre coerente con lo stato reale
        if (currentPath != null) UpdateLoopText();
        if (!advancing && playlist.Current >= 0 && engine.Get("eof-reached") == "yes")   // keep-open: a fine brano mpv resta fermo sull'ultimo istante
        {
            int n = playlist.MoveNext(auto: true);
            if (n >= 0) { advancing = true; OpenFile(playlist.Items[n]); RefreshPlaylist(n); }
            else { advancing = true; PlayBtn.Content = "▶ Play"; }
        }
        if (!seeking && dur > 0) Seek.Value = Math.Clamp(pos / dur, 0, 1);
    }

    static string Fmt(double s)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, s));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    // ---------- dispositivi e impostazioni ----------
    void FillDevices()
    {
        try
        {
            var devs = engine.AudioDevices();
            Device.ItemsSource = devs.Select(d => d.Description).ToList();
            Device.SelectedIndex = 0;
            Device.SelectionChanged += (_, _) => { if (Device.SelectedIndex >= 0 && Device.SelectedIndex < devs.Count) engine.AudioDevice = devs[Device.SelectedIndex].Name; };
        }
        catch { /* elenco non disponibile: resta "auto" */ }
    }

    string SettingsPath => FileProfileStore.DefaultPath("settings.txt");

    void LoadSettings()
    {
        try
        {
            foreach (var line in File.ReadAllLines(SettingsPath))
            {
                var kv = line.Split('=', 2); if (kv.Length < 2) continue;
                if (kv[0] is "reference" or "target" && decimal.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) RefHz.Value = t;
                if (kv[0] == "volume" && double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) Vol.Value = v;
                if (kv[0] == "mode" && kv[1] == "keep") ModeKeep.IsChecked = true;
                if (kv[0] == "playlistwidth" && double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var w)) RootGrid.ColumnDefinitions[2].Width = new GridLength(Math.Clamp(w, 200, 700));
            }
        }
        catch { }
    }

    void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllLines(SettingsPath, [
                FormattableString.Invariant($"reference={RefHz.Value}"), FormattableString.Invariant($"volume={Vol.Value}"),
                $"mode={(ModeKeep.IsChecked == true ? "keep" : "vari")}",
                FormattableString.Invariant($"playlistwidth={RootGrid.ColumnDefinitions[2].ActualWidth:0}")]);
        }
        catch { }
    }
}
