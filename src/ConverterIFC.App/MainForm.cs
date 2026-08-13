using System.Diagnostics;
using ConverterIFC.Configuration;
using ConverterIFC.Contracts;
using ConverterIFC.Jobs;
using ConverterIFC.RevitDiscovery;
using ConverterIFC.Storage;

namespace ConverterIFC.App;

internal sealed class MainForm : Form
{
    private readonly TextBox _sourceText = new() { Dock = DockStyle.Fill };
    private readonly TextBox _outputText = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _versionCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly Label _revitPathLabel = new() { AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly CheckBox _subdirectoriesCheck = new() { Text = "Включая подпапки", AutoSize = true };
    private readonly CheckBox _overwriteCheck = new() { Text = "Перезаписывать существующие IFC", AutoSize = true };
    private readonly CheckBox _minimizeCheck = new() { Text = "Сворачивать Revit", AutoSize = true, Checked = true };
    private readonly Button _scanButton = new() { Text = "Сканировать", AutoSize = true };
    private readonly Button _locateButton = new() { Text = "Указать Revit.exe", AutoSize = true };
    private readonly Button _startButton = new() { Text = "Запустить конвертацию", AutoSize = true };
    private readonly Button _openOutputButton = new() { Text = "Открыть результат", AutoSize = true };
    private readonly DataGridView _grid = new();
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill };
    private readonly ToolStripStatusLabel _statusLabel = new("Готово к работе.");

    private readonly SettingsStore _settingsStore = new();
    private readonly RevitInstallLocator _revitLocator = new();
    private readonly RvtVersionDetector _versionDetector = new();
    private readonly ConversionLauncher _launcher = new();
    private readonly Dictionary<string, string> _batchStates = new(StringComparer.OrdinalIgnoreCase);
    private AppSettings _settings;
    private List<ScannedModel> _scannedModels = new();
    private string _lastScanSignature = string.Empty;
    private int _batchGroupIndex;
    private int _batchGroupCount;
    private ConversionJob? _activeJob;
    private string? _activeJobPath;
    private Process? _activeProcess;
    private CancellationTokenSource? _monitorCancellation;

    public MainForm()
    {
        _settings = _settingsStore.Load();
        Text = "IFConvert 0.3 — RVT в IFC";
        Icon = LoadApplicationIcon();
        MinimumSize = new Size(920, 620);
        Size = new Size(1120, 720);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9F);

        ConfigureGrid();
        Controls.Add(BuildLayout());
        RestoreSettings();
        WireEvents();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveSettings();
        _monitorCancellation?.Cancel();
        base.OnFormClosing(e);
    }

    private Control BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 1,
            RowCount = 7
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = "IFConvert — пакетная конвертация RVT → IFC",
            AutoSize = true,
            Font = new Font(Font.FontFamily, 16F, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 12)
        };
        root.Controls.Add(title, 0, 0);

        root.Controls.Add(BuildPathRow("Папка с RVT", _sourceText, BrowseSource), 0, 1);
        root.Controls.Add(BuildPathRow("Папка для IFC", _outputText, BrowseOutput), 0, 2);

        var options = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 5,
            Margin = new Padding(0, 10, 0, 10)
        };
        options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        options.Controls.Add(new Label { Text = "Версия Revit", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 7, 8, 0) }, 0, 0);
        options.Controls.Add(_versionCombo, 1, 0);
        options.Controls.Add(_revitPathLabel, 2, 0);
        _locateButton.Click += (_, _) => LocateRevitExecutable();
        options.Controls.Add(_locateButton, 3, 0);
        options.Controls.Add(_scanButton, 4, 0);

        var checks = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.LeftToRight,
            Margin = new Padding(0, 8, 0, 0)
        };
        checks.Controls.Add(_subdirectoriesCheck);
        checks.Controls.Add(_overwriteCheck);
        checks.Controls.Add(_minimizeCheck);
        options.Controls.Add(checks, 0, 1);
        options.SetColumnSpan(checks, 5);
        root.Controls.Add(options, 0, 3);

        root.Controls.Add(_grid, 0, 4);

        var actions = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 10, 0, 6) };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.Controls.Add(_startButton, 0, 0);
        actions.Controls.Add(_openOutputButton, 1, 0);
        actions.Controls.Add(_progress, 2, 0);
        root.Controls.Add(actions, 0, 5);

        var statusStrip = new StatusStrip { SizingGrip = false };
        statusStrip.Items.Add(_statusLabel);
        root.Controls.Add(statusStrip, 0, 6);
        return root;
    }

    private static Control BuildPathRow(string caption, TextBox textBox, EventHandler browseHandler)
    {
        var row = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 3, 0, 3) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        row.Controls.Add(textBox, 1, 0);
        var button = new Button { Text = "Обзор…", AutoSize = true };
        button.Click += browseHandler;
        row.Controls.Add(button, 2, 0);
        return row;
    }

    private void ConfigureGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.ReadOnly = true;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Model", HeaderText = "Модель RVT", FillWeight = 29 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Version", HeaderText = "Версия", Width = 100, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "State", HeaderText = "Состояние", Width = 130, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Result", HeaderText = "Результат IFC", FillWeight = 29 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Message", HeaderText = "Сообщение", FillWeight = 42 });
        foreach (DataGridViewColumn column in _grid.Columns)
        {
            if (column.AutoSizeMode != DataGridViewAutoSizeColumnMode.None)
            {
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            }
        }
    }

    private void WireEvents()
    {
        _versionCombo.SelectedIndexChanged += (_, _) =>
        {
            ClearScanResults();
            UpdateRevitPathLabel();
        };
        _scanButton.Click += async (_, _) => await ScanModelsAsync();
        _startButton.Click += async (_, _) => await StartConversionAsync();
        _openOutputButton.Click += (_, _) => OpenOutputDirectory();
        _sourceText.TextChanged += (_, _) => ClearScanResults();
        _subdirectoriesCheck.CheckedChanged += (_, _) => ClearScanResults();
    }

    private void RestoreSettings()
    {
        _versionCombo.Items.Add("Автоопределение");
        for (var version = RevitInstallLocator.MinimumVersion; version <= RevitInstallLocator.MaximumVersion; version++)
        {
            _versionCombo.Items.Add($"Revit {version}");
        }

        _sourceText.Text = _settings.SourceDirectory;
        _outputText.Text = _settings.OutputDirectory;
        _subdirectoriesCheck.Checked = _settings.IncludeSubdirectories;
        _overwriteCheck.Checked = _settings.OverwriteExisting;
        _minimizeCheck.Checked = _settings.MinimizeRevit;
        _versionCombo.SelectedIndex = _settings.AutoDetectVersion
            ? 0
            : Math.Clamp(
                _settings.SelectedRevitVersion - RevitInstallLocator.MinimumVersion + 1,
                1,
                _versionCombo.Items.Count - 1);
        UpdateRevitPathLabel();
    }

    private void SaveSettings()
    {
        _settings.SourceDirectory = _sourceText.Text.Trim();
        _settings.OutputDirectory = _outputText.Text.Trim();
        _settings.AutoDetectVersion = IsAutoDetect;
        if (!IsAutoDetect)
        {
            _settings.SelectedRevitVersion = SelectedVersion;
        }
        _settings.IncludeSubdirectories = _subdirectoriesCheck.Checked;
        _settings.OverwriteExisting = _overwriteCheck.Checked;
        _settings.MinimizeRevit = _minimizeCheck.Checked;
        _settingsStore.Save(_settings);
    }

    private bool IsAutoDetect => _versionCombo.SelectedIndex == 0;

    private int SelectedVersion => RevitInstallLocator.MinimumVersion + _versionCombo.SelectedIndex - 1;

    private void BrowseSource(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Выберите папку с моделями RVT",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(_sourceText.Text) ? _sourceText.Text : string.Empty
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _sourceText.Text = dialog.SelectedPath;
        if (string.IsNullOrWhiteSpace(_outputText.Text))
        {
            _outputText.Text = Path.Combine(dialog.SelectedPath, "IFC");
        }
    }

    private void BrowseOutput(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Выберите папку для готовых IFC",
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(_outputText.Text) ? _outputText.Text : string.Empty
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _outputText.Text = dialog.SelectedPath;
        }
    }

    private void LocateRevitExecutable()
    {
        if (IsAutoDetect)
        {
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = $"Укажите Revit.exe для версии {SelectedVersion}",
            Filter = "Revit (Revit.exe)|Revit.exe",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (!RevitInstallLocator.IsMatchingExecutable(dialog.FileName, SelectedVersion))
        {
            MessageBox.Show(
                this,
                $"Путь должен вести к файлу Revit.exe. Соответствие версии будет проверено при запуске.",
                "Неверный Revit.exe",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        _settings.RevitPaths.RemoveAll(item => item.Version == SelectedVersion);
        _settings.RevitPaths.Add(new RevitPathSetting { Version = SelectedVersion, ExecutablePath = dialog.FileName });
        SaveSettings();
        UpdateRevitPathLabel();
    }

    private void UpdateRevitPathLabel()
    {
        _locateButton.Enabled = !IsAutoDetect;
        if (IsAutoDetect)
        {
            var installedVersions = Enumerable.Range(
                    RevitInstallLocator.MinimumVersion,
                    RevitInstallLocator.MaximumVersion - RevitInstallLocator.MinimumVersion + 1)
                .Where(version => _revitLocator.FindExecutable(version, _settings) is not null)
                .ToArray();
            _revitPathLabel.Text = installedVersions.Length == 0
                ? "Revit 2021–2026 не найден"
                : "Найдены Revit: " + string.Join(", ", installedVersions);
            _revitPathLabel.ForeColor = installedVersions.Length == 0 ? Color.Firebrick : Color.DarkGreen;
            return;
        }

        var path = _revitLocator.FindExecutable(SelectedVersion, _settings);
        _revitPathLabel.Text = path is null ? "Не найден" : path;
        _revitPathLabel.ForeColor = path is null ? Color.Firebrick : Color.DarkGreen;
    }

    private async Task<bool> ScanModelsAsync()
    {
        try
        {
            if (!Directory.Exists(_sourceText.Text.Trim()))
            {
                throw new DirectoryNotFoundException("Выберите существующую папку с RVT.");
            }

            _scanButton.Enabled = false;
            _startButton.Enabled = false;
            _versionCombo.Enabled = false;
            _locateButton.Enabled = false;
            _statusLabel.Text = IsAutoDetect
                ? "Сканирование RVT и определение версий…"
                : "Сканирование RVT…";
            UseWaitCursor = true;

            var sourceDirectory = _sourceText.Text.Trim();
            var includeSubdirectories = _subdirectoriesCheck.Checked;
            var autoDetect = IsAutoDetect;
            var manualVersion = autoDetect ? (int?)null : SelectedVersion;
            var files = await Task.Run(() => ConversionJobFactory.Scan(sourceDirectory, includeSubdirectories));
            var scanned = await Task.Run(() => files.Select(file =>
            {
                if (manualVersion.HasValue)
                {
                    return new ScannedModel(
                        file,
                        manualVersion.Value,
                        true,
                        $"Версия Revit {manualVersion.Value} указана вручную.");
                }

                var detection = _versionDetector.Detect(file);
                return new ScannedModel(file, detection.Version, detection.IsSupported, detection.Message);
            }).ToList());

            _scannedModels = scanned;
            _lastScanSignature = CurrentScanSignature;
            RenderScannedModels();

            var runnableCount = scanned.Count(model => model.IsRunnable);
            var versions = scanned
                .Where(model => model.IsRunnable)
                .Select(model => model.Version!.Value)
                .Distinct()
                .OrderBy(version => version)
                .ToArray();
            _statusLabel.Text = files.Count == 0
                ? "Модели RVT не найдены."
                : $"Найдено: {files.Count}; готово к очереди: {runnableCount}; версии: {(versions.Length == 0 ? "—" : string.Join(", ", versions))}.";
            _progress.Maximum = Math.Max(1, scanned.Count);
            _progress.Value = 0;
            return runnableCount > 0;
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
            return false;
        }
        finally
        {
            UseWaitCursor = false;
            _scanButton.Enabled = true;
            _startButton.Enabled = true;
            _versionCombo.Enabled = true;
            _locateButton.Enabled = !IsAutoDetect;
        }
    }

    private void RenderScannedModels()
    {
        _grid.Rows.Clear();
        foreach (var model in _scannedModels)
        {
            var outputPath = BuildOutputPath(model.SourcePath);
            var versionText = model.Version.HasValue ? $"Revit {model.Version}" : "Не определена";
            var state = model.IsRunnable ? "В очереди" : "Ошибка версии";
            var rowIndex = _grid.Rows.Add(model.SourcePath, versionText, state, outputPath, model.Message);
            var row = _grid.Rows[rowIndex];
            row.Tag = model.SourcePath;
            row.DefaultCellStyle.BackColor = model.IsRunnable ? Color.White : Color.MistyRose;
        }
    }

    private string BuildOutputPath(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(_outputText.Text))
        {
            return string.Empty;
        }

        var relative = Path.GetRelativePath(_sourceText.Text.Trim(), sourcePath);
        return Path.Combine(
            _outputText.Text.Trim(),
            Path.GetDirectoryName(relative) ?? string.Empty,
            Path.GetFileNameWithoutExtension(sourcePath) + ".ifc");
    }

    private void ClearScanResults()
    {
        _scannedModels.Clear();
        _lastScanSignature = string.Empty;
        _batchStates.Clear();
        _grid.Rows.Clear();
        _progress.Value = 0;
    }

    private string CurrentScanSignature => string.Join(
        "|",
        _sourceText.Text.Trim(),
        _subdirectoriesCheck.Checked,
        IsAutoDetect,
        IsAutoDetect ? 0 : SelectedVersion);

    private async Task StartConversionAsync()
    {
        if (_activeProcess is { HasExited: false })
        {
            ShowError("Конвертация уже выполняется.");
            return;
        }

        try
        {
            ValidateInputs();
            SaveSettings();

            if (_scannedModels.Count == 0 || _lastScanSignature != CurrentScanSignature)
            {
                if (!await ScanModelsAsync())
                {
                    return;
                }
            }

            var runnableModels = _scannedModels.Where(model => model.IsRunnable).ToArray();
            if (runnableModels.Length == 0)
            {
                throw new InvalidOperationException("Нет моделей с поддерживаемой версией Revit 2021–2026.");
            }

            var groups = runnableModels
                .GroupBy(model => model.Version!.Value)
                .OrderBy(group => group.Key)
                .ToArray();
            var missingVersions = groups
                .Select(group => group.Key)
                .Where(version => _revitLocator.FindExecutable(version, _settings) is null)
                .ToArray();
            if (missingVersions.Length > 0)
            {
                throw new FileNotFoundException(
                    "Не найдены установленные Revit: " + string.Join(", ", missingVersions)
                    + ". Выберите нужную версию вручную, укажите Revit.exe, затем вернитесь в режим автоопределения.");
            }

            SetRunningState(true);
            _monitorCancellation = new CancellationTokenSource();
            _batchStates.Clear();
            foreach (var model in _scannedModels)
            {
                _batchStates[model.SourcePath] = model.IsRunnable ? ItemStates.Queued : ItemStates.Failed;
            }

            _batchGroupCount = groups.Length;
            for (var groupIndex = 0; groupIndex < groups.Length; groupIndex++)
            {
                _monitorCancellation.Token.ThrowIfCancellationRequested();
                var group = groups[groupIndex];
                _batchGroupIndex = groupIndex + 1;
                _activeJob = ConversionJobFactory.CreateForFiles(
                    _sourceText.Text.Trim(),
                    _outputText.Text.Trim(),
                    group.Key,
                    group.Select(model => model.SourcePath),
                    _overwriteCheck.Checked);
                _activeJobPath = ConversionJobFactory.GetJobFilePath(_activeJob);
                RenderJob(_activeJob);
                _activeProcess = _launcher.Launch(
                    _activeJob,
                    _activeJobPath,
                    _settings,
                    AppContext.BaseDirectory);

                if (_minimizeCheck.Checked)
                {
                    _ = ConversionLauncher.MinimizeWhenReadyAsync(_activeProcess, _monitorCancellation.Token);
                }

                await MonitorJobAsync(_monitorCancellation.Token);
                await WaitForRevitExitAsync(_activeProcess, _monitorCancellation.Token);
                _activeProcess.Dispose();
                _activeProcess = null;
            }

            var completed = _batchStates.Count(pair => pair.Value == ItemStates.Completed);
            var unsuccessful = _batchStates.Count - completed;
            _statusLabel.Text = unsuccessful == 0
                ? $"Готово: {completed} из {completed}."
                : $"Очередь завершена. Готово: {completed}; с ошибкой или пропущено: {unsuccessful}.";
            System.Media.SystemSounds.Asterisk.Play();
        }
        catch (OperationCanceledException)
        {
            _statusLabel.Text = "Мониторинг остановлен; Revit может продолжать обработку.";
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
        finally
        {
            SetRunningState(false);
        }
    }

    private async Task MonitorJobAsync(CancellationToken cancellationToken)
    {
        if (_activeProcess is null || _activeJobPath is null)
        {
            return;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (JobFileStore.TryLoad(_activeJobPath, out var current) && current is not null)
            {
                _activeJob = current;
                RenderJob(current);
                if (IsFinished(current.State))
                {
                    return;
                }
            }

            if (_activeProcess.HasExited)
            {
                await Task.Delay(500, cancellationToken);
                if (JobFileStore.TryLoad(_activeJobPath, out var afterExit)
                    && afterExit is not null
                    && IsFinished(afterExit.State))
                {
                    _activeJob = afterExit;
                    RenderJob(afterExit);
                    return;
                }

                throw new InvalidOperationException(
                    $"Revit завершился с кодом {_activeProcess.ExitCode}, не закончив очередь. См. журнал задания.");
            }

            await Task.Delay(750, cancellationToken);
        }
    }

    private static async Task WaitForRevitExitAsync(Process process, CancellationToken cancellationToken)
    {
        if (process.HasExited)
        {
            return;
        }

        using var firstWait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        firstWait.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(firstWait.Token);
            return;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            process.CloseMainWindow();
        }

        using var secondWait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        secondWait.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(secondWait.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                "Очередь этой версии закончена, но Revit не закрылся. Закройте Revit вручную и повторите запуск для оставшихся моделей.");
        }
    }

    private void RenderJob(ConversionJob job)
    {
        foreach (var item in job.Items)
        {
            var row = _grid.Rows
                .Cast<DataGridViewRow>()
                .FirstOrDefault(candidate => string.Equals(
                    candidate.Tag as string,
                    item.SourcePath,
                    StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                var rowIndex = _grid.Rows.Add(item.SourcePath, $"Revit {job.RevitVersion}", string.Empty, item.OutputPath, string.Empty);
                _grid.Rows[rowIndex].Tag = item.SourcePath;
                row = _grid.Rows[rowIndex];
            }

            row.Cells["Model"].Value = item.SourcePath;
            row.Cells["Version"].Value = $"Revit {job.RevitVersion}";
            row.Cells["State"].Value = TranslateItemState(item.State);
            row.Cells["Result"].Value = item.OutputPath;
            row.Cells["Message"].Value = BuildItemMessage(item);
            row.DefaultCellStyle.BackColor = item.State switch
            {
                ItemStates.Completed => Color.Honeydew,
                ItemStates.Failed => Color.MistyRose,
                ItemStates.Skipped => Color.LemonChiffon,
                ItemStates.Opening or ItemStates.Exporting => Color.AliceBlue,
                _ => Color.White
            };
            _batchStates[item.SourcePath] = item.State;
        }

        var completed = _batchStates.Count(pair => pair.Value is ItemStates.Completed or ItemStates.Failed or ItemStates.Skipped);
        _progress.Maximum = Math.Max(1, _batchStates.Count);
        _progress.Value = Math.Min(completed, _progress.Maximum);
        _statusLabel.Text = $"{TranslateJobState(job.State)} — Revit {job.RevitVersion}, группа {_batchGroupIndex}/{_batchGroupCount}. {job.Message} ({completed}/{_batchStates.Count})";
    }

    private static string BuildItemMessage(ConversionItem item)
    {
        if (item.State != ItemStates.Exporting
            || !DateTime.TryParse(item.StartedUtc, out var startedUtc))
        {
            return item.Message;
        }

        var elapsed = DateTime.UtcNow - startedUtc.ToUniversalTime();
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        var duration = elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        return $"{item.Message} Идёт {duration}. На большой модели Revit может показывать «Не отвечает» во время расчёта.";
    }

    private void ValidateInputs()
    {
        if (!Directory.Exists(_sourceText.Text.Trim()))
        {
            throw new DirectoryNotFoundException("Выберите существующую папку с RVT.");
        }

        if (string.IsNullOrWhiteSpace(_outputText.Text))
        {
            throw new InvalidOperationException("Укажите папку для IFC.");
        }
    }

    private void SetRunningState(bool running)
    {
        _startButton.Enabled = !running;
        _scanButton.Enabled = !running;
        _sourceText.Enabled = !running;
        _outputText.Enabled = !running;
        _versionCombo.Enabled = !running;
        _locateButton.Enabled = !running && !IsAutoDetect;
    }

    private void OpenOutputDirectory()
    {
        var path = _outputText.Text.Trim();
        if (!Directory.Exists(path))
        {
            ShowError("Выходная папка ещё не существует.");
            return;
        }

        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
    }

    private void ShowError(string message)
    {
        _statusLabel.Text = message;
        MessageBox.Show(this, message, "IFConvert", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static bool IsFinished(string state) => state is
        JobStates.Completed or JobStates.CompletedWithErrors or JobStates.Failed;

    private static string TranslateItemState(string state) => state switch
    {
        ItemStates.Queued => "В очереди",
        ItemStates.Opening => "Открывается",
        ItemStates.Exporting => "Экспортируется",
        ItemStates.Completed => "Готово",
        ItemStates.Skipped => "Пропущено",
        ItemStates.Failed => "Ошибка",
        _ => state
    };

    private static string TranslateJobState(string state) => state switch
    {
        JobStates.Queued => "В очереди",
        JobStates.StartingRevit => "Запуск Revit",
        JobStates.Running => "Выполняется",
        JobStates.Completed => "Готово",
        JobStates.CompletedWithErrors => "Завершено с ошибками",
        JobStates.Failed => "Ошибка задания",
        _ => state
    };

    private static Icon LoadApplicationIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("IFConvert.ico")
            ?? throw new InvalidOperationException("В сборке отсутствует иконка IFConvert.");
        using var icon = new Icon(stream);
        return (Icon)icon.Clone();
    }

    private sealed record ScannedModel(
        string SourcePath,
        int? Version,
        bool IsRunnable,
        string Message);
}
