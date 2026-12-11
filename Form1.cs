using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RamFocus;

public partial class Form1 : Form
{
    private readonly Label memoryLabel = new();
    private readonly ProgressBar memoryBar = new();
    private readonly ComboBox targetCombo = new();
    private readonly DataGridView processGrid = new();
    private readonly CheckBox automaticTrim = new();
    private readonly NumericUpDown threshold = new();
    private readonly Label statusLabel = new();
    private readonly System.Windows.Forms.Timer refreshTimer = new();
    private readonly HashSet<int> selectedBackgroundProcesses = [];
    private bool updatingGrid;
    private bool lowMemoryMode;

    public Form1()
    {
        InitializeComponent();
        Text = "RamFocus - управление памятью";
        MinimumSize = new Size(760, 520);
        ClientSize = new Size(900, 640);
        BuildInterface();
        refreshTimer.Interval = 2000;
        refreshTimer.Tick += (_, _) => RefreshData();
        Shown += (_, _) =>
        {
            RefreshData();
            refreshTimer.Start();
        };
        FormClosed += (_, _) => refreshTimer.Stop();
    }

    private void BuildInterface()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16),
            ColumnCount = 1,
            RowCount = 5,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 90));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        Controls.Add(layout);

        memoryLabel.Dock = DockStyle.Fill;
        memoryLabel.Font = new Font(Font, FontStyle.Bold);
        memoryLabel.TextAlign = ContentAlignment.MiddleLeft;
        memoryLabel.Text = "Загрузка данных о памяти...";
        memoryBar.Dock = DockStyle.Bottom;
        memoryBar.Height = 22;
        var memoryPanel = new Panel { Dock = DockStyle.Fill };
        memoryPanel.Controls.Add(memoryLabel);
        memoryPanel.Controls.Add(memoryBar);
        layout.Controls.Add(memoryPanel, 0, 0);

        var targetPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(0, 4, 0, 4),
        };
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        targetPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        targetPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        targetPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        targetPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        var targetLabel = new Label
        {
            Text = "Приоритетная задача (процесс)",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        targetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        targetCombo.Dock = DockStyle.Fill;
        targetCombo.DisplayMember = nameof(ProcessEntry.DisplayName);
        var applyButton = new Button { Text = "Применить приоритеты", AutoSize = true };
        applyButton.Click += (_, _) => ApplyMemoryPriorities();
        var targetHint = new Label
        {
            Text = "Целевой процесс получит высокий приоритет памяти; отметьте фоновые процессы ниже.",
            Dock = DockStyle.Fill,
            ForeColor = SystemColors.GrayText,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        targetPanel.Controls.Add(targetLabel, 0, 0);
        targetPanel.SetColumnSpan(targetLabel, 2);
        targetPanel.Controls.Add(targetCombo, 0, 1);
        targetPanel.Controls.Add(applyButton, 1, 1);
        targetPanel.Controls.Add(targetHint, 0, 2);
        targetPanel.SetColumnSpan(targetHint, 2);
        layout.Controls.Add(targetPanel, 0, 1);

        var gridHeader = new Label
        {
            Text = "Фоновые процессы с пониженным приоритетом памяти",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font(Font, FontStyle.Bold),
        };
        layout.Controls.Add(gridHeader, 0, 2);

        processGrid.Dock = DockStyle.Fill;
        processGrid.AllowUserToAddRows = false;
        processGrid.AllowUserToDeleteRows = false;
        processGrid.AllowUserToResizeRows = false;
        processGrid.MultiSelect = false;
        processGrid.RowHeadersVisible = false;
        processGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        processGrid.AutoGenerateColumns = false;
        processGrid.Columns.Add(new DataGridViewCheckBoxColumn
        {
            Name = "Selected",
            HeaderText = "Снизить",
            Width = 70,
        });
        processGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Name",
            HeaderText = "Процесс",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            ReadOnly = true,
        });
        processGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Pid",
            HeaderText = "PID",
            Width = 80,
            ReadOnly = true,
        });
        processGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "WorkingSet",
            HeaderText = "Физическая память",
            Width = 150,
            ReadOnly = true,
        });
        processGrid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (processGrid.IsCurrentCellDirty)
                processGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        processGrid.CellValueChanged += (_, args) =>
        {
            if (!updatingGrid && args.RowIndex >= 0 && args.ColumnIndex == 0 &&
                processGrid.Rows[args.RowIndex].Tag is int pid)
            {
                if (Convert.ToBoolean(processGrid.Rows[args.RowIndex].Cells[0].Value))
                    selectedBackgroundProcesses.Add(pid);
                else
                    selectedBackgroundProcesses.Remove(pid);
            }
        };
        layout.Controls.Add(processGrid, 0, 3);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 2,
            Padding = new Padding(0, 8, 0, 0),
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        automaticTrim.Text = "Автоматически освобождать память при нехватке";
        automaticTrim.AutoSize = true;
        automaticTrim.CheckedChanged += (_, _) =>
        {
            if (!automaticTrim.Checked)
                lowMemoryMode = false;
        };
        threshold.Minimum = 5;
        threshold.Maximum = 80;
        threshold.Value = 15;
        threshold.Width = 58;
        threshold.TextAlign = HorizontalAlignment.Right;
        var thresholdLabel = new Label
        {
            Text = "Свободно меньше, чем:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(10, 7, 4, 0),
        };
        var percentLabel = new Label
        {
            Text = "%",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Padding = new Padding(2, 7, 0, 0),
        };
        var trimButton = new Button { Text = "Освободить сейчас", AutoSize = true };
        trimButton.Click += (_, _) => TrimSelectedProcesses();
        statusLabel.Text = "Системное сжатие памяти выполняет Windows.";
        statusLabel.Dock = DockStyle.Fill;
        statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        statusLabel.ForeColor = SystemColors.GrayText;
        footer.Controls.Add(automaticTrim, 0, 0);
        footer.Controls.Add(thresholdLabel, 1, 0);
        footer.Controls.Add(threshold, 2, 0);
        footer.Controls.Add(percentLabel, 3, 0);
        footer.Controls.Add(trimButton, 0, 1);
        footer.SetColumnSpan(trimButton, 2);
        footer.Controls.Add(statusLabel, 2, 1);
        footer.SetColumnSpan(statusLabel, 2);
        layout.Controls.Add(footer, 0, 4);
    }

    private void RefreshData()
    {
        try
        {
            var memory = NativeMethods.GetMemoryStatus();
            var used = memory.TotalPhysical - memory.AvailablePhysical;
            memoryLabel.Text =
                $"ОЗУ: {FormatBytes(used)} занято из {FormatBytes(memory.TotalPhysical)}; " +
                $"доступно {FormatBytes(memory.AvailablePhysical)} ({memory.AvailablePhysical * 100 / memory.TotalPhysical}%)";
            memoryBar.Maximum = 100;
            memoryBar.Value = (int)Math.Clamp(used * 100 / memory.TotalPhysical, 0, 100);

            using var currentProcess = Process.GetCurrentProcess();
            var currentSession = currentProcess.SessionId;
            var entries = new List<ProcessEntry>();
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    if (process.Id <= 4 || process.Id == Environment.ProcessId ||
                        process.SessionId != currentSession)
                        continue;

                    entries.Add(new ProcessEntry(
                        process.Id,
                        process.ProcessName,
                        process.WorkingSet64));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // A process may exit or become inaccessible while the list is refreshed.
                }
                finally
                {
                    process.Dispose();
                }
            }

            UpdateProcessLists(entries);
            if (automaticTrim.Checked)
            {
                var freePercent = memory.AvailablePhysical * 100 / memory.TotalPhysical;
                if (freePercent <= (ulong)threshold.Value && !lowMemoryMode)
                {
                    lowMemoryMode = true;
                    TrimSelectedProcesses();
                }
                else if (freePercent >= (ulong)threshold.Value + 5)
                {
                    lowMemoryMode = false;
                }
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            statusLabel.Text = $"Не удалось обновить данные: {ex.Message}";
        }
    }

    private void UpdateProcessLists(List<ProcessEntry> entries)
    {
        var selectedTargetId = (targetCombo.SelectedItem as ProcessEntry)?.Id;
        var liveIds = entries.Select(entry => entry.Id).ToHashSet();
        selectedBackgroundProcesses.RemoveWhere(pid => !liveIds.Contains(pid));

        targetCombo.BeginUpdate();
        targetCombo.Items.Clear();
        foreach (var entry in entries.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase))
            targetCombo.Items.Add(entry);
        targetCombo.SelectedItem = entries.FirstOrDefault(entry => entry.Id == selectedTargetId);
        targetCombo.EndUpdate();

        updatingGrid = true;
        processGrid.Rows.Clear();
        foreach (var entry in entries.OrderByDescending(entry => entry.WorkingSetBytes))
        {
            var index = processGrid.Rows.Add(
                selectedBackgroundProcesses.Contains(entry.Id),
                entry.Name,
                entry.Id,
                FormatBytes(entry.WorkingSetBytes));
            processGrid.Rows[index].Tag = entry.Id;
        }
        updatingGrid = false;
    }

    private void ApplyMemoryPriorities()
    {
        var target = targetCombo.SelectedItem as ProcessEntry;
        if (target is null)
        {
            statusLabel.Text = "Сначала выберите приоритетный процесс.";
            return;
        }

        var succeeded = 0;
        var failed = 0;
        if (TrySetMemoryPriority(target.Id, 5))
            succeeded++;
        else
            failed++;

        foreach (var pid in selectedBackgroundProcesses)
        {
            if (pid == target.Id)
                continue;
            if (TrySetMemoryPriority(pid, 1))
                succeeded++;
            else
                failed++;
        }

        statusLabel.Text = $"Приоритеты применены: {succeeded}; недоступно: {failed}.";
    }

    private void TrimSelectedProcesses()
    {
        var targetId = (targetCombo.SelectedItem as ProcessEntry)?.Id;
        var trimmed = 0;
        var failed = 0;
        foreach (var pid in selectedBackgroundProcesses.ToArray())
        {
            if (pid == targetId)
                continue;
            if (TrySetMemoryPriority(pid, 1) && NativeMethods.TrimWorkingSet(pid))
                trimmed++;
            else
                failed++;
        }

        statusLabel.Text = $"Обработано фоновых процессов: {trimmed}; недоступно: {failed}.";
    }

    private static bool TrySetMemoryPriority(int processId, uint priority)
    {
        return NativeMethods.SetMemoryPriority(processId, priority);
    }

    private static string FormatBytes(long bytes) => FormatBytes((ulong)Math.Max(bytes, 0));

    private static string FormatBytes(ulong bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.0} {units[unit]}";
    }

    private sealed record ProcessEntry(int Id, string Name, long WorkingSetBytes)
    {
        public string DisplayName => $"{Name} (PID {Id})";
        public override string ToString() => DisplayName;
    }
}

internal static class NativeMethods
{
    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessSetInformation = 0x0200;
    private const int ProcessMemoryPriority = 0;

    public static bool SetMemoryPriority(int processId, uint priority)
    {
        using var process = OpenProcess(ProcessQueryInformation | ProcessSetInformation, false, processId);
        return !process.IsInvalid &&
            SetProcessInformation(process, ProcessMemoryPriority, ref priority, sizeof(uint));
    }

    public static bool TrimWorkingSet(int processId)
    {
        using var process = OpenProcess(ProcessQueryInformation | ProcessSetQuota, false, processId);
        return !process.IsInvalid && EmptyWorkingSet(process);
    }

    public static MemoryStatus GetMemoryStatus()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return new MemoryStatus(status.TotalPhysical, status.AvailablePhysical);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(
        SafeProcessHandle process,
        int processInformationClass,
        ref uint processInformation,
        int processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EmptyWorkingSet(SafeProcessHandle process);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    public readonly record struct MemoryStatus(ulong TotalPhysical, ulong AvailablePhysical);
}
