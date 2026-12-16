using AdoMyTasks.Theming;
using System.Text.Json;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace AdoMyTasks;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<WorkItemRow> _rows = [];
    private readonly ICollectionView _view;
    private AdoClient? _client;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        if (Theme.IsDark && Application.Current.TryFindResource(typeof(ComboBox)) is Style darkCombo)
        {
            // The list's drop-downs follow Windows' dark control style instead of the light default.
            var combo = new Style(typeof(ComboBox), darkCombo);
            combo.Setters.Add(new Setter(MarginProperty, new Thickness(4, 3, 4, 3)));
            combo.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
            combo.Setters.Add(new Setter(MinHeightProperty, 26.0));
            combo.Setters.Add(new Setter(PaddingProperty, new Thickness(8, 2, 4, 2)));
            combo.Setters.Add(new EventSetter(PreviewMouseWheelEvent, new MouseWheelEventHandler(Combo_PreviewMouseWheel)));
            Resources["CellCombo"] = combo;
        }
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = o => Passes((WorkItemRow)o);
        ItemsGrid.ItemsSource = _view;
        ItemsGrid.SizeChanged += (_, _) => FitTitleColumn();
        RestoreView();

        Loaded += async (_, _) =>
        {
            // The update question comes after the list (and the first-start calendar question), not on top of them.
            await ConnectAsync();
            await CheckForUpdateAsync(quiet: true);
        };
        Loaded += (_, _) =>
        {
            // For checking the first-start question on a PC that has already answered it.
            if (Environment.GetCommandLineArgs().Contains("--ask-calendar"))
                Dispatcher.BeginInvoke(() => AskForCalendarOnce(force: true), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            _ = Updater.CleanUpAsync();
        };
        Closing += OnClosing;

        // For checking offline mode: "--offline" (or "--offline 40" for 40 seconds) pretends Azure DevOps is
        // unreachable; "--cache-dir <folder>" reads and writes the offline copy somewhere else.
        var args = Environment.GetCommandLineArgs();
        var off = Array.IndexOf(args, "--offline");
        if (off >= 0)
            AdoClient.SimulateOutageUntil = off + 1 < args.Length && int.TryParse(args[off + 1], out var seconds)
                ? DateTime.Now.AddSeconds(seconds) : DateTime.MaxValue;
        var dir = Array.IndexOf(args, "--cache-dir");
        if (dir >= 0 && dir + 1 < args.Length) OfflineCache.Folder = args[dir + 1];
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private IEnumerable<WorkItemRow> Dirty => _rows.Where(r => r.IsDirty);

    // ---------- mode and filters ----------

    private const string Unassigned = "Unassigned";
    private bool _others;          // false: assigned to me; true: assigned to someone else or nobody
    private bool _settingFilters;  // true while the drop-downs are being filled from code

    // ---------- remembered view: list, sort and filters as they were last left ----------

    private readonly ViewState _viewState = ViewState.Load();

    private void RestoreView()
    {
        _settingFilters = true;
        _others = _viewState.Others;
        ModeBox.SelectedIndex = _others ? 1 : 0;
        ShowClosed.IsChecked = _viewState.ShowClosed;
        GroupBySprint.IsChecked = _viewState.GroupBySprint;
        _settingFilters = false;

        // After ItemsSource is set: assigning it clears any earlier sort.
        var direction = _viewState.SortDescending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        _view.SortDescriptions.Clear();
        _view.SortDescriptions.Add(new SortDescription(_viewState.SortBy, direction));
        foreach (var column in ItemsGrid.Columns)
            column.SortDirection = column.SortMemberPath == _viewState.SortBy ? direction : null;
        ApplyGrouping();

        // The grid applies a header click after this event, so read the result a moment later.
        ItemsGrid.Sorting += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            ApplyGrouping(); // a header click drops the sprint order; put it back in front
            if (_view.SortDescriptions.FirstOrDefault(s => s.PropertyName != SprintProperty) is not { PropertyName: not null } sort) return;
            _viewState.SortBy = sort.PropertyName;
            _viewState.SortDescending = sort.Direction == ListSortDirection.Descending;
            _viewState.Save();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private const string SprintProperty = nameof(WorkItemRow.Sprint);

    /// <summary>
    /// Groups the list by sprint when the box is ticked. The sprints themselves are ordered by name,
    /// latest first with "no sprint" last; the column sort applies inside each sprint.
    /// </summary>
    private void ApplyGrouping()
    {
        var on = GroupBySprint.IsChecked == true;
        if (on) FitTitleColumn(); // before the groups appear
        var grouped = _view.GroupDescriptions.Count > 0;
        var sorted = _view.SortDescriptions.Count > 0 && _view.SortDescriptions[0].PropertyName == SprintProperty;
        if (on == grouped && on == sorted) return;
        using (_view.DeferRefresh())
        {
            _view.GroupDescriptions.Clear();
            for (var i = _view.SortDescriptions.Count - 1; i >= 0; i--)
                if (_view.SortDescriptions[i].PropertyName == SprintProperty) _view.SortDescriptions.RemoveAt(i);
            if (on)
            {
                _view.GroupDescriptions.Add(new PropertyGroupDescription(SprintProperty));
                _view.SortDescriptions.Insert(0, new SortDescription(SprintProperty, ListSortDirection.Descending));
            }
        }
        FitTitleColumn();
    }

    /// <summary>
    /// Ungrouped, the Title column simply takes the space that is left. Grouped, that setting makes the
    /// dark theme squash every column, so the Title column is given the left-over width in pixels instead
    /// and kept up to date when the window or the visible columns change.
    /// </summary>
    private void FitTitleColumn()
    {
        if (GroupBySprint.IsChecked != true)
        {
            if (!TitleCol.Width.IsStar) TitleCol.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            return;
        }
        var others = ItemsGrid.Columns.Where(c => c != TitleCol && c.Visibility == Visibility.Visible)
            .Sum(c => c.Width.IsAbsolute ? c.Width.Value : c.ActualWidth);
        var free = ItemsGrid.ActualWidth > 0 ? ItemsGrid.ActualWidth - others - SystemParameters.VerticalScrollBarWidth - 2 : 400;
        var width = Math.Max(TitleCol.MinWidth, Math.Floor(free));
        if (!TitleCol.Width.IsAbsolute || Math.Abs(TitleCol.Width.Value - width) > 0.5) TitleCol.Width = new DataGridLength(width);
    }

    private void GroupBySprint_Click(object sender, RoutedEventArgs e)
    {
        ApplyGrouping();
        RememberView();
    }

    private string? WantedFilter(ComboBox box) =>
        box == ProjectFilter ? _viewState.Project : box == StateFilter ? _viewState.State
        : box == TypeFilter ? _viewState.Type : _viewState.Assignee;

    /// <summary>Called when the user (not the code) changed a filter, the list or Show closed.</summary>
    private void RememberView()
    {
        _viewState.Others = _others;
        _viewState.ShowClosed = ShowClosed.IsChecked == true;
        _viewState.GroupBySprint = GroupBySprint.IsChecked == true;
        _viewState.Project = Chosen(ProjectFilter);
        _viewState.State = Chosen(StateFilter);
        _viewState.Type = Chosen(TypeFilter);
        if (_others) _viewState.Assignee = Chosen(AssigneeFilter);
        _viewState.Save();
    }

    /// <summary>A filter drop-down's choice, or null when it is on its first "All …" entry.</summary>
    private static string? Chosen(ComboBox box) => box.SelectedIndex > 0 ? box.SelectedItem as string : null;

    private bool Passes(WorkItemRow row)
    {
        var search = SearchBox.Text.Trim().TrimStart('#');
        if (search.Length > 0 && !row.Matches(search)) return false;
        if (Chosen(ProjectFilter) is { } project && row.Project != project) return false;
        if (Chosen(StateFilter) is { } state && row.State != state) return false;
        if (Chosen(TypeFilter) is { } type && row.Type != type) return false;
        if (_others && Chosen(AssigneeFilter) is { } who && (who == Unassigned ? row.AssignedTo.Length > 0 : row.AssignedTo != who))
            return false;
        return true;
    }

    /// <summary>Fills the filter drop-downs from the loaded rows, keeping a choice that still exists.</summary>
    private void RebuildFilters()
    {
        _settingFilters = true;
        void Fill(ComboBox box, string all, IEnumerable<string> values, IEnumerable<string>? first = null)
        {
            // The remembered choice comes back as soon as the loaded list contains it again.
            var keep = Chosen(box) ?? WantedFilter(box);
            var items = new List<string> { all };
            items.AddRange(first ?? []);
            items.AddRange(values.Where(v => v.Length > 0).Distinct().OrderBy(v => v, StringComparer.CurrentCultureIgnoreCase));
            box.ItemsSource = items;
            box.SelectedIndex = keep is not null && items.IndexOf(keep) is var i and > 0 ? i : 0;
        }

        Fill(ProjectFilter, "All projects", _rows.Select(r => r.Project));
        Fill(StateFilter, "All states", _rows.Select(r => r.State));
        Fill(TypeFilter, "All types", _rows.Select(r => r.Type));
        Fill(AssigneeFilter, "Anyone", _rows.Select(r => r.AssignedTo),
            _rows.Any(r => r.AssignedTo.Length == 0) ? [Unassigned] : null);
        AssigneeFilter.Visibility = AssignedCol.Visibility = _others ? Visibility.Visible : Visibility.Collapsed;
        ActiveCol.Visibility = _others ? Visibility.Collapsed : Visibility.Visible;
        _settingFilters = false;
        ItemsGrid.Tag = _rows.Count <= 150; // sprint groups start open unless the list is long
        FitTitleColumn(); // the visible columns differ between the two lists
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        _view.Refresh();
        var shown = _view.Cast<object>().Count();
        var filtered = new[] { ProjectFilter, StateFilter, TypeFilter, AssigneeFilter }.Any(b => Chosen(b) is not null);
        ClearFiltersBtn.Visibility = filtered ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = _rows.Count == 0 ? "" : shown == _rows.Count ? $"{shown} shown" : $"{shown} of {_rows.Count} shown";
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_settingFilters || !IsLoaded) return;
        ApplyFilters();
        RememberView();
    }

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        _settingFilters = true;
        foreach (var box in new[] { ProjectFilter, StateFilter, TypeFilter, AssigneeFilter }) box.SelectedIndex = 0;
        _settingFilters = false;
        ApplyFilters();
        RememberView();
    }

    private async void Mode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_settingFilters || !IsLoaded) return;
        var wantOthers = ModeBox.SelectedIndex == 1;
        if (wantOthers == _others) return;
        if (_busy || !ConfirmLosingChanges("switch lists"))
        {
            _settingFilters = true;
            ModeBox.SelectedIndex = _others ? 1 : 0; // put the choice back
            _settingFilters = false;
            return;
        }
        _others = wantOthers;
        RememberView();
        await LoadAsync();
    }

    // ---------- connection ----------

    private async Task ConnectAsync()
    {
        var cred = CredentialStore.Load();
        // Detail and graph windows belong to the old connection.
        foreach (var window in Application.Current.Windows.Cast<Window>().Where(w => w is DetailWindow or GraphWindow or EstimateWindow).ToList())
            window.Close();
        _client?.Dispose();
        _client = null;
        _rows.Clear();

        SetOffline(null);
        if (cred is null)
        {
            ConnectPanel.Visibility = Visibility.Visible;
            OrgText.Text = "";
            StatusText.Text = "Not connected.";
            UpdateCommands();
            return;
        }

        ConnectPanel.Visibility = Visibility.Collapsed;
        OrgText.Text = cred.Value.Org;
        _client = new AdoClient(cred.Value.Org, cred.Value.Pat);
        await LoadAsync();
        AskForCalendarOnce();
    }

    /// <summary>The first time the app is connected, offer to set the calendar link. Never asked twice.</summary>
    private void AskForCalendarOnce(bool force = false)
    {
        if (!force && (AppOptions.Current.CalendarAsked || MeetingCalendar.IsConfigured)) return;
        if (!force) AppOptions.Current.MarkCalendarAsked();
        if (!CalendarPromptWindow.Show(this)) return;
        _ = LoadTimesAsync(_rows.ToList(), ++_timesVersion);
        StatusText.Text = $"Calendar link saved. {MeetingCalendar.Status} Hours since started is being recalculated.";
    }

    // ---------- updates ----------

    private UpdateInfo? _update;
    private bool _updating;

    /// <summary>
    /// Asks GitHub for a newer release and, when there is one, asks whether to install it. At start-up
    /// (quiet) nothing is said when there is no update or GitHub cannot be reached.
    /// </summary>
    private async Task CheckForUpdateAsync(bool quiet)
    {
        try
        {
            _update = await Updater.CheckAsync(PretendVersion());
        }
        catch (Exception ex)
        {
            if (!quiet) MessageBox.Show(this, ex.Message, "Check for updates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UpdateBtn.Visibility = _update is null ? Visibility.Collapsed : Visibility.Visible;
        if (_update is not null)
        {
            UpdateBtn.Content = $"Update to {_update.Version}";
            UpdateBtn.ToolTip = $"Version {_update.Version} is available (you have {Updater.Current}). Downloads it from GitHub and restarts the app.";
            await InstallUpdateAsync();
        }
        else if (!quiet)
        {
            MessageBox.Show(this, $"You have the latest version ({Updater.Current}).", "Check for updates",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void Update_Click(object sender, RoutedEventArgs e) => await InstallUpdateAsync();

    /// <summary>For checking the update question: "--pretend-version 0.9" makes the app believe it is that old.</summary>
    private static Version? PretendVersion()
    {
        var args = Environment.GetCommandLineArgs();
        var at = Array.IndexOf(args, "--pretend-version");
        return at >= 0 && at + 1 < args.Length && Version.TryParse(args[at + 1], out var v) ? Updater.Normalise(v) : null;
    }

    private async Task InstallUpdateAsync()
    {
        if (_update is not { } update || _updating) return;
        if (!UpdateWindow.Confirm(this, update, PretendVersion() ?? Updater.Current, Dirty.Any())) return;

        _updating = true;
        UpdateBtn.IsEnabled = false;
        UpdateSpinner();
        try
        {
            var progress = new Progress<double>(p => UpdateBtn.Content = $"Downloading… {p:P0}");
            await Updater.InstallAndRestartAsync(update, progress);
            foreach (var row in _rows) row.Discard(); // already confirmed above; closing should not ask again
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _updating = false;
            UpdateSpinner();
            UpdateBtn.IsEnabled = true;
            UpdateBtn.Content = $"Update to {update.Version}";
            MessageBox.Show(this, ex.Message, "Update", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string ConnectionStatus => _client is null ? "Not connected to Azure DevOps"
        : _offline ? $"Offline: {_client.Org} could not be loaded"
        : _lastLoadOk ? $"Connected to {_client.Org}"
        : $"Connection to {_client.Org} saved, but the last load failed";

    private void Options_Click(object sender, RoutedEventArgs e)
    {
        switch (OptionsWindow.Show(this, ConnectionStatus, ConnDot.Fill))
        {
            case OptionsResult.Saved:
                // Same history, new working hours: work the times out again.
                _ = LoadTimesAsync(_rows.ToList(), ++_timesVersion);
                StatusText.Text = $"Working time: {TimeTracking.WorkingHoursLabel}. Hours since started is being recalculated.";
                break;
            case OptionsResult.SavedNeedsRestart:
                // Colours are fixed when a window is built, so switching theme means starting again.
                if (Dirty.Any() && MessageBox.Show(this,
                        "The app restarts to switch theme, and your unsaved changes would be lost.\n\nRestart now?",
                        "Options", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                {
                    StatusText.Text = "The theme will change the next time you start the app.";
                    _ = LoadTimesAsync(_rows.ToList(), ++_timesVersion);
                    break;
                }
                if (Environment.ProcessPath is { } exe) System.Diagnostics.Process.Start(exe);
                Application.Current.Shutdown();
                break;
            case OptionsResult.ChangeConnection:
                Settings_Click(sender, e);
                break;
            case OptionsResult.CheckForUpdates:
                _ = CheckForUpdateAsync(quiet: false);
                break;
        }
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !ConfirmLosingChanges("change the connection")) return;
        var dialog = new SettingsWindow(_client is null ? null : _lastLoadOk) { Owner = this };
        if (dialog.ShowDialog() == true) await ConnectAsync();
    }

    // ---------- loading ----------

    private async Task LoadAsync()
    {
        if (_client is null || _busy) return;
        var others = _others;
        SetBusy(true, others ? "Loading work items not assigned to you…" : "Loading your work items…");
        try
        {
            var client = _client;
            const int limit = 1000;
            var ids = await client.GetMyWorkItemIdsAsync(ShowClosed.IsChecked == true, limit, others);
            var items = await client.GetWorkItemsAsync(ids);

            // Read each distinct work item type once (states, transitions, fields).
            var keys = items.Select(i =>
            {
                var f = i.GetProperty("fields");
                return (Project: f.GetProperty(F.Project).GetString() ?? "", Type: f.GetProperty(F.Type).GetString() ?? "");
            }).ToList();
            await Task.WhenAll(keys.Distinct().Select(k => client.GetTypeInfoAsync(k.Project, k.Type)));

            foreach (var row in _rows) row.PropertyChanged -= Row_PropertyChanged;
            _rows.Clear();
            for (var i = 0; i < items.Count; i++)
            {
                var info = await client.GetTypeInfoAsync(keys[i].Project, keys[i].Type);
                var row = new WorkItemRow(client.Org, items[i], info);
                row.PropertyChanged += Row_PropertyChanged;
                _rows.Add(row);
            }

            // Keep a copy for when Azure DevOps cannot be reached.
            var types = new List<(string, string, TypeInfo)>();
            foreach (var k in keys.Distinct())
                types.Add((k.Project, k.Type, await client.GetTypeInfoAsync(k.Project, k.Type)));
            var includesClosed = ShowClosed.IsChecked == true;
            var org = client.Org;
            _ = Task.Run(() => OfflineCache.Save(org, others, includesClosed, ids.Count >= limit, items, types));

            SetOffline(null);
            _lastLoadOk = true;
            RebuildFilters();
            var whose = others ? "not assigned to you" : "assigned to you";
            SetBusy(false, _rows.Count == 0
                ? $"No work items are {whose}."
                : $"{_rows.Count} work item{(_rows.Count == 1 ? "" : "s")} {whose}" +
                  (ids.Count >= limit ? $" (the {limit:N0} most recently changed)" : "") + $" · updated {DateTime.Now:HH:mm}");
            // Working out time in Active reads each item's history; only done for your own list.
            ++_timesVersion;
            if (!others)
            {
                // Meetings first: the time figures take them off.
                Background(+1);
                try { await MeetingCalendar.EnsureLoadedAsync(); }
                finally { Background(-1); }
                if (MeetingCalendar.LastError is { } calendarError)
                    StatusText.Text += " · Calendar not read: " + calendarError;
                _ = LoadTimesAsync(_rows.ToList(), _timesVersion);
            }
        }
        catch (Exception ex)
        {
            _lastLoadOk = false;
            // Whatever stopped the load (no network, Azure DevOps down, sign-in refused): fall back to the saved copy.
            if (ex is AdoException && _client is { } current)
                ShowOfflineCopy(current, others, ex.Message);
            else
                SetBusy(false, "Could not load: " + ex.Message);
        }
    }

    // ---------- offline mode ----------

    private bool _offline;
    private System.Windows.Threading.DispatcherTimer? _offlineTimer;

    /// <summary>Azure DevOps cannot be reached: show the last saved list, read-only.</summary>
    private void ShowOfflineCopy(AdoClient client, bool others, string reason)
    {
        var copy = OfflineCache.Load(client.Org, others);
        foreach (var row in _rows) row.PropertyChanged -= Row_PropertyChanged;
        _rows.Clear();
        ++_timesVersion;
        if (copy != null)
            foreach (var item in copy.Items)
            {
                try
                {
                    var f = item.GetProperty("fields");
                    var row = new WorkItemRow(client.Org, item,
                        copy.TypeFor(f.GetProperty(F.Project).GetString() ?? "", f.GetProperty(F.Type).GetString() ?? ""))
                    { Editable = false };
                    if (!others && Annotations.Get(client.Org, row.Id) is { } saved) row.ShowSavedHours(saved);
                    _rows.Add(row);
                }
                catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
                {
                    // an item the saved copy holds in a shape this version cannot read
                }
            }

        var whose = others ? "not assigned to you" : "assigned to you";
        SetOffline(copy is null
            ? $"Offline: the work items {whose} could not be loaded from Azure DevOps, and no copy has been saved on this PC yet. " +
              "A copy is saved each time the list loads. Reason: " + reason
            : $"Offline: showing the work items {whose} as saved {When(copy.SavedAt)}" +
              (copy.IncludesClosed ? ", closed ones included" : "") +
              ". They cannot be changed until Azure DevOps answers again; the app keeps checking. Reason: " + reason);
        RebuildFilters();
        SetBusy(false, copy is null ? "Offline, nothing saved to show"
            : $"Offline · {_rows.Count} work item{(_rows.Count == 1 ? "" : "s")} from the copy saved {When(copy.SavedAt)}");
    }

    private static string When(DateTime saved) =>
        saved.Date == DateTime.Today ? $"today at {saved:HH:mm}"
        : saved.Date == DateTime.Today.AddDays(-1) ? $"yesterday at {saved:HH:mm}"
        : $"on {saved:d MMM} at {saved:HH:mm}";

    /// <summary>Shows or hides the offline notice; null means online.</summary>
    private void SetOffline(string? notice)
    {
        _offline = notice != null;
        OfflineBar.Visibility = OfflineBadge.Visibility = _offline ? Visibility.Visible : Visibility.Collapsed;
        if (notice != null) OfflineText.Text = notice;

        if (_offline && _offlineTimer is null)
        {
            _offlineTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _offlineTimer.Tick += async (_, _) => await ReconnectIfBackAsync();
            _offlineTimer.Start();
        }
        else if (!_offline && _offlineTimer != null)
        {
            _offlineTimer.Stop();
            _offlineTimer = null;
        }
    }

    private bool _probing;

    /// <summary>While offline, checks quietly whether Azure DevOps answers again and reloads when it does.</summary>
    private async Task ReconnectIfBackAsync()
    {
        if (!_offline || _busy || _probing || _client is not { } client) return;
        _probing = true;
        try
        {
            await client.ProbeAsync();
        }
        catch (AdoException)
        {
            return; // still not working
        }
        finally
        {
            _probing = false;
        }
        if (_offline && !_busy) await LoadAsync();
    }

    private async void OfflineRetry_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private int _timesVersion;
    private bool _lastLoadOk;

    /// <summary>Called when an item was changed outside the list (the detail window's state buttons).</summary>
    public async Task OnItemChangedExternallyAsync(JsonElement updated)
    {
        if (_client is null || !updated.TryGetProperty("id", out var idValue)) return;
        var id = idValue.GetInt32();
        if (_rows.FirstOrDefault(r => r.Id == id) is not { } row) return;
        row.ApplyKeepingEdits(updated, await _client.GetTypeInfoAsync(row.Project, row.Type));
        UpdateCommands();
        _ = LoadTimesAsync([row], _timesVersion);
    }

    /// <summary>
    /// Fills the "Hours since started" column in the background, a few items at a time, from each item's
    /// state history. A newer list load (higher version) makes an older run stop.
    /// </summary>
    private async Task LoadTimesAsync(IReadOnlyList<WorkItemRow> rows, int version)
    {
        if (_client is not { } client || _offline) return; // the history cannot be read offline
        using var gate = new SemaphoreSlim(4);
        Background(+1);
        try
        {
            await LoadTimesCoreAsync(rows, version, client, gate);
        }
        finally
        {
            Background(-1);
        }
    }

    private Task LoadTimesCoreAsync(IReadOnlyList<WorkItemRow> rows, int version, AdoClient client, SemaphoreSlim gate) =>
        Task.WhenAll(rows.Select(async row =>
        {
            await gate.WaitAsync();
            try
            {
                if (version != _timesVersion) return;
                var history = await client.GetStateHistoryAsync(row.Id);
                if (version == _timesVersion)
                    row.Time = Annotations.Record(client.Org, row.Id, TimeTracking.Summarise(history, DateTime.Now));
            }
            catch (Exception)
            {
                // leave the cell empty; the detail window shows the reason if opened
            }
            finally
            {
                gate.Release();
            }
        }));

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmLosingChanges("refresh")) await LoadAsync();
    }

    private async void ShowClosed_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !ConfirmLosingChanges("reload the list"))
        {
            ShowClosed.IsChecked = ShowClosed.IsChecked != true; // put the tick back
            return;
        }
        RememberView();
        await LoadAsync();
    }

    // ---------- saving ----------

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

    private async Task SaveAsync()
    {
        if (_client is null || _busy) return;
        var dirty = Dirty.ToList();
        if (dirty.Count == 0) return;
        if (dirty.Any(r => !r.IsValid))
        {
            StatusText.Text = "Fix the highlighted numbers before saving.";
            return;
        }

        if (!SaveConfirmWindow.Confirm(this, dirty)) return;

        SetBusy(true, $"Saving {dirty.Count} work item{(dirty.Count == 1 ? "" : "s")}…");
        int saved = 0, failed = 0;
        foreach (var row in dirty)
        {
            try
            {
                var updated = await _client.UpdateWorkItemAsync(row.Id, row.BuildPatch());
                row.Apply(updated, await _client.GetTypeInfoAsync(row.Project, row.Type));
                saved++;
            }
            catch (AdoException ex)
            {
                row.Error = ex.Status is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed
                    ? "This item was changed in Azure DevOps after it was loaded. Refresh and try again."
                    : ex.Message;
                failed++;
            }
            catch (Exception ex)
            {
                row.Error = ex.Message;
                failed++;
            }
        }

        _ = LoadTimesAsync(dirty, _timesVersion); // a state change moves the clock
        SetBusy(false, failed == 0
            ? $"Saved {saved} work item{(saved == 1 ? "" : "s")}."
            : $"Saved {saved}, {failed} failed. Hover the ⚠ on a red row to see why.");
    }

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows.Where(r => r.IsDirty || r.HasError).ToList()) row.Discard();
        StatusText.Text = "Changes discarded.";
        UpdateCommands();
    }

    // ---------- UI plumbing ----------

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName is nameof(WorkItemRow.IsDirty) or nameof(WorkItemRow.HasError))
            UpdateCommands();
    }

    private void UpdateCommands()
    {
        var count = Dirty.Count();
        SaveBtn.Content = count > 0 ? $"Save ({count})" : "Save";
        SaveBtn.IsEnabled = !_busy && count > 0;
        DiscardBtn.IsEnabled = !_busy && (count > 0 || _rows.Any(r => r.HasError));
        RefreshBtn.IsEnabled = !_busy && _client != null;

        // Connection indicator on the toolbar button.
        ConnDot.Fill = Wi.Frozen(_client is null ? "#B2B2B2" : _lastLoadOk ? "#339933" : "#FF9D00");
        SettingsBtn.ToolTip = "Working hours and connection. " + ConnectionStatus + ".";
        GraphBtn.IsEnabled = !_busy && _client != null && _rows.Count > 0;
        var picked = SelectedRows().Count;
        GraphBtn.Content = picked >= 2 ? $"Graph of {picked} selected" : "Dependency graph";
        GraphBtn.ToolTip = picked >= 2
            ? "Show only the selected work items and the links between them"
            : "Show how your work items are linked to each other and to other work.\n" +
              "To graph only some of them, select several rows first (Ctrl+click or Shift+click).";
        SettingsBtn.IsEnabled = !_busy;
        ShowClosed.IsEnabled = !_busy && _client != null;
        ModeBox.IsEnabled = !_busy && _client != null;
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        BusyOverlay.Child = busy ? AdoMyTasks.Busy.Pill(status) : null;
        BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy) Keyboard.ClearFocus(); // no typing into a list that is about to be replaced
        Cursor = busy ? Cursors.AppStarting : null;
        StatusText.Text = status;
        UpdateCommands();
        UpdateSpinner();
    }

    // Work that goes on after the list is shown (reading the calendar, working out hours, downloading an update).
    private int _background;

    private void UpdateSpinner() =>
        StatusSpinner.Visibility = _busy || _background > 0 || _updating ? Visibility.Visible : Visibility.Collapsed;

    private void Background(int change)
    {
        _background += change;
        UpdateSpinner();
    }

    private bool ConfirmLosingChanges(string action)
    {
        var count = Dirty.Count();
        if (count == 0) return true;
        return MessageBox.Show(this,
            $"You have unsaved changes on {count} work item{(count == 1 ? "" : "s")}. Discard them and {action}?",
            "Unsaved changes", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmLosingChanges("close")) e.Cancel = true;
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await SaveAsync();
        }
        else if (e.Key == Key.F5)
        {
            e.Handled = true;
            if (ConfirmLosingChanges("refresh")) await LoadAsync();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilters();
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var id = SearchedId();
        OpenIdBtn.Content = id is null ? "" : $"Open #{id}";
        OpenIdBtn.Visibility = id is null || _client is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The work item ID typed in the search box ("1234" or "#1234"), if that is all it contains.</summary>
    private int? SearchedId() =>
        int.TryParse(SearchBox.Text.Trim().TrimStart('#'), out var id) && id > 0 ? id : null;

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OpenSearchedId();
    }

    private void OpenId_Click(object sender, RoutedEventArgs e) => OpenSearchedId();

    private void OpenSearchedId()
    {
        if (_client != null && SearchedId() is { } id) DetailWindow.Open(_client, id);
    }

    private void Id_Click(object sender, RoutedEventArgs e)
    {
        if (_client != null && (sender as FrameworkContentElement)?.DataContext is WorkItemRow row)
            DetailWindow.Open(_client, row.Id);
    }

    private void Estimate_Click(object sender, RoutedEventArgs e)
    {
        if (_client != null && (sender as FrameworkElement)?.DataContext is WorkItemRow row)
            new EstimateWindow(_client, row.Id, ApplierFor(row.Id)) { Owner = this }.Show();
    }

    /// <summary>
    /// Where an accepted estimate for this item goes (Original (h) and/or Story points, as unsaved
    /// edits), or null when the item is not in the list or has neither field.
    /// </summary>
    public EstimateTarget? ApplierFor(int id)
    {
        if (_rows.FirstOrDefault(r => r.Id == id) is not { } found || !(found.HasOriginal || found.HasStoryPoints))
            return null;

        return new EstimateTarget(found.HasOriginal, found.HasStoryPoints, (hours, points) =>
        {
            // Look the row up again: the list may have been reloaded while Claude was thinking.
            if (_rows.FirstOrDefault(r => r.Id == id) is not { } row)
            {
                StatusText.Text = $"Work item {id} is no longer in the list, so the estimate was not applied.";
                return;
            }
            static string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            var set = new List<string>();
            if (hours is { } h && row.HasOriginal)
            {
                row.OriginalEstimate.Text = N(h);
                set.Add($"Original (h) = {N(h)}");
            }
            if (points is { } p && row.HasStoryPoints)
            {
                row.StoryPoints.Text = N(p);
                set.Add($"Story points = {N(p)}");
            }
            StatusText.Text = set.Count == 0
                ? $"Nothing was changed on {id}."
                : $"{id}: {string.Join(", ", set)}. Press Save to send to Azure DevOps.";
        });
    }

    private void SetHours_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not WorkItemRow row) return;
        var basis = row.UseActiveAsCompleted();
        var what = $"{row.Id}: Completed (h) = {row.CompletedWork.Text}" + (basis is not null
            ? $", Remaining (h) = {row.RemainingWork.Text} ({basis}, minus completed)"
            : row.HasRemaining ? "; Remaining (h) left as it is because the task has no estimate or remaining hours to subtract from" : "");
        if (row.TimeBreakdown is { } sum) what += " [" + sum.Replace("\n", "  ") + "]";
        StatusText.Text = row.IsDirty
            ? what + ". Press Save to send to Azure DevOps."
            : what + ". Nothing to save, the values already match.";
    }

    /// <summary>The rows selected in the list, in the order they are shown.</summary>
    private List<WorkItemRow> SelectedRows()
    {
        var selected = ItemsGrid.SelectedItems.OfType<WorkItemRow>().ToHashSet();
        return selected.Count == 0 ? [] : ItemsGrid.Items.OfType<WorkItemRow>().Where(selected.Contains).ToList();
    }

    private void ItemsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ItemsGrid)) UpdateCommands(); // not the drop-downs inside the cells
    }

    private void Graph_Click(object sender, RoutedEventArgs e)
    {
        if (_client is null || _rows.Count == 0) return;
        var picked = SelectedRows();
        if (picked.Count >= 2)
        {
            // Only the selected items: nothing is added from their links, and every one of them is drawn.
            new GraphWindow(_client, picked.Select(r => r.Id).ToList(), hops: 0,
                caption: $"{picked.Count} selected work items", seedsAreMine: !_others, onlySeeds: true).Show();
            return;
        }
        new GraphWindow(_client, _rows.Select(r => r.Id).ToList(), hops: 1, caption: "My work items",
            seedsAreMine: true).Show();
    }

    private void Number_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();

    /// <summary>Scrolling over a closed drop-down should scroll the list, not change the value.</summary>
    private void Combo_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox { IsDropDownOpen: false } combo) return;
        e.Handled = true;
        if (VisualTreeHelper.GetParent(combo) is UIElement parent)
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = MouseWheelEvent,
                Source = combo,
            });
    }
}
