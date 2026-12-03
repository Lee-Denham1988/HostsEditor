using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace HostsEditor;

public partial class MainWindow : Window
{
    private const string HostsPath = @"C:\Windows\System32\drivers\etc\hosts";
    private readonly ObservableCollection<HostEntry> _entries = [];
    private List<string> _sourceLines = [];
    private bool _dirty;

    public MainWindow()
    {
        InitializeComponent();
        EntriesGrid.ItemsSource = _entries;
        var view = CollectionViewSource.GetDefaultView(_entries);
        view.Filter = FilterEntry;
        PrivilegeLabel.Text = IsAdministrator() ? "●  Administrator access" : "●  Standard access";
        PrivilegeLabel.Foreground = IsAdministrator() ? Brushes.LightGreen : Brushes.Khaki;
        LoadFile();
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    private void LoadFile()
    {
        try
        {
            var text = File.ReadAllText(HostsPath, Encoding.Default);
            _sourceLines = Regex.Split(text, "\r\n|\n|\r").ToList();
            if (_sourceLines.Count > 0 && _sourceLines[^1].Length == 0) _sourceLines.RemoveAt(_sourceLines.Count - 1);
            _entries.Clear();
            for (var i = 0; i < _sourceLines.Count; i++)
            {
                var parsed = ParseLine(_sourceLines[i], i);
                if (parsed is not null) _entries.Add(parsed);
            }
            _dirty = false;
            SaveButton.IsEnabled = false;
            StatusText.Text = "Loaded " + Path.GetFileName(HostsPath) + "  •  " + File.GetLastWriteTime(HostsPath).ToString("h:mm tt");
            UpdateSummary();
            CollectionViewSource.GetDefaultView(_entries).Refresh();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Couldn't read the hosts file.\n\n{ex.Message}", "Hosts Studio", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "Unable to load hosts file";
        }
    }

    private static HostEntry? ParseLine(string line, int index)
    {
        var trimmed = line.Trim();
        var enabled = true;
        var content = trimmed;
        if (content.StartsWith('#'))
        {
            var candidate = content[1..].TrimStart();
            if (!Regex.IsMatch(candidate, @"^(\d{1,3}\.){3}\d{1,3}\s|^[0-9a-fA-F:]+\s")) return null;
            content = candidate;
            enabled = false;
        }
        var commentAt = content.IndexOf('#');
        var comment = commentAt >= 0 ? content[(commentAt + 1)..].Trim() : "";
        var mappings = (commentAt >= 0 ? content[..commentAt] : content).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (mappings.Length < 2) return null;
        return new HostEntry(index, line, mappings[0], mappings.Skip(1).ToArray(), comment, enabled);
    }

    private bool FilterEntry(object item)
    {
        if (item is not HostEntry e) return false;
        var query = SearchBox.Text.Trim();
        return query.Length == 0 || (e.Address + " " + e.HostsText + " " + e.Comment).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (EntriesGrid is null) return;
        CollectionViewSource.GetDefaultView(_entries).Refresh();
        ResultCount.Text = $"{EntriesGrid.Items.Count} result{(EntriesGrid.Items.Count == 1 ? "" : "s")}";
    }

    private void UpdateSummary()
    {
        TotalCount.Text = _entries.Count.ToString();
        ActiveCount.Text = _entries.Count(x => x.Enabled).ToString();
        ResultCount.Text = $"{EntriesGrid.Items.Count} result{(EntriesGrid.Items.Count == 1 ? "" : "s")}";
        try { SizeCount.Text = $"{new FileInfo(HostsPath).Length / 1024.0:0.#} KB"; } catch { SizeCount.Text = "— KB"; }
    }

    private void MarkDirty()
    {
        _dirty = true;
        SaveButton.IsEnabled = true;
        StatusText.Text = "Unsaved changes";
        UpdateSummary();
        EntriesGrid.Items.Refresh();
    }

    private HostEntry? Selected => EntriesGrid.SelectedItem as HostEntry;

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new EntryDialog { Owner = this, Title = "Add hosts entry" };
        if (dialog.ShowDialog() == true)
        {
            _entries.Add(new HostEntry(-1, "", dialog.Address, dialog.Hostnames.Split(' ', StringSplitOptions.RemoveEmptyEntries), dialog.Comment, dialog.Enabled));
            MarkDirty();
        }
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) { SelectPrompt(); return; }
        var dialog = new EntryDialog(item) { Owner = this, Title = "Edit hosts entry" };
        if (dialog.ShowDialog() == true)
        {
            item.Address = dialog.Address;
            item.Hostnames = dialog.Hostnames.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            item.Comment = dialog.Comment;
            item.Enabled = dialog.Enabled;
            item.RaiseAll();
            MarkDirty();
        }
    }

    private void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) { SelectPrompt(); return; }
        item.Enabled = !item.Enabled;
        item.RaiseAll();
        ((System.Windows.Controls.Button)sender).Content = item.Enabled ? "Disable" : "Enable";
        MarkDirty();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) { SelectPrompt(); return; }
        if (MessageBox.Show(this, $"Remove the mapping for {item.HostsText}?", "Remove entry", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _entries.Remove(item);
        MarkDirty();
    }

    private void Grid_DoubleClick(object sender, MouseButtonEventArgs e) => Edit_Click(sender, e);

    private void SelectPrompt() => MessageBox.Show(this, "Select an entry first.", "Hosts Studio", MessageBoxButton.OK, MessageBoxImage.Information);

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && MessageBox.Show(this, "Discard your unsaved changes and reload the file?", "Reload hosts file", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        LoadFile();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var current = Regex.Split(File.ReadAllText(HostsPath, Encoding.Default), "\r\n|\n|\r").ToList();
            if (current.Count > 0 && current[^1].Length == 0) current.RemoveAt(current.Count - 1);
            var originalHash = string.Join("\n", _sourceLines);
            var diskHash = string.Join("\n", current);
            if (originalHash != diskHash)
            {
                if (MessageBox.Show(this, "The hosts file changed on disk since you opened it. Overwrite those external changes?", "File changed", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                _sourceLines = current;
            }

            var byLine = _entries.Where(x => x.SourceIndex >= 0).ToDictionary(x => x.SourceIndex);
            var output = new List<string>();
            for (var i = 0; i < _sourceLines.Count; i++)
            {
                var entry = byLine.GetValueOrDefault(i);
                if (entry is null) output.Add(_sourceLines[i]);
                else if (_entries.Contains(entry)) output.Add(entry.ToLine());
            }
            output.AddRange(_entries.Where(x => x.SourceIndex < 0).Select(x => x.ToLine()));
            var result = string.Join(Environment.NewLine, output) + Environment.NewLine;
            var temp = HostsPath + ".hosts-studio.tmp";
            File.WriteAllText(temp, result, Encoding.Default);
            File.Replace(temp, HostsPath, HostsPath + ".hosts-studio.bak", true);
            File.Delete(HostsPath + ".hosts-studio.bak");
            LoadFile();
            StatusText.Text = "Saved successfully  •  " + DateTime.Now.ToString("h:mm tt");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Couldn't save the hosts file. Run Hosts Studio as administrator and try again.\n\n{ex.Message}", "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public sealed class HostEntry : INotifyPropertyChanged
{
    private string _address;
    private string[] _hostnames;
    private string _comment;
    private bool _enabled;
    public HostEntry(int index, string raw, string address, string[] hosts, string comment, bool enabled)
    { SourceIndex = index; OriginalLine = raw; _address = address; _hostnames = hosts; _comment = comment; _enabled = enabled; }
    public int SourceIndex { get; }
    public string OriginalLine { get; }
    public string Address { get => _address; set { _address = value; OnChanged(); } }
    public string[] Hostnames { get => _hostnames; set { _hostnames = value; OnChanged(); OnChanged(nameof(HostsText)); } }
    public string HostsText => string.Join("  ", Hostnames);
    public string Comment { get => _comment; set { _comment = value; OnChanged(); } }
    public bool Enabled { get => _enabled; set { _enabled = value; OnChanged(); OnChanged(nameof(Status)); OnChanged(nameof(StatusBrush)); } }
    public string Status => Enabled ? "Enabled" : "Disabled";
    public Brush StatusBrush => Enabled ? new SolidColorBrush(Color.FromRgb(47, 167, 122)) : new SolidColorBrush(Color.FromRgb(145, 153, 168));
    public string ToLine() => $"{(Enabled ? "" : "# ")}{Address}\t{string.Join(" ", Hostnames)}{(string.IsNullOrWhiteSpace(Comment) ? "" : "  # " + Comment)}";
    public void RaiseAll() { OnChanged(nameof(Address)); OnChanged(nameof(Hostnames)); OnChanged(nameof(HostsText)); OnChanged(nameof(Comment)); OnChanged(nameof(Enabled)); OnChanged(nameof(Status)); OnChanged(nameof(StatusBrush)); }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([System.Runtime.CompilerServices.CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

internal sealed class EntryDialog : Window
{
    private readonly System.Windows.Controls.TextBox _address = new();
    private readonly System.Windows.Controls.TextBox _hosts = new();
    private readonly System.Windows.Controls.TextBox _comment = new();
    private readonly System.Windows.Controls.CheckBox _enabled = new() { Content = "Enabled", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
    public string Address => _address.Text.Trim();
    public string Hostnames => _hosts.Text.Trim();
    public string Comment => _comment.Text.Trim();
    public bool Enabled => _enabled.IsChecked == true;

    public EntryDialog(HostEntry? entry = null)
    {
        Width = 460; Height = 430; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White; Foreground = new SolidColorBrush(Color.FromRgb(23, 32, 51)); FontFamily = new FontFamily("Segoe UI");
        if (entry is not null) { _address.Text = entry.Address; _hosts.Text = string.Join(" ", entry.Hostnames); _comment.Text = entry.Comment; _enabled.IsChecked = entry.Enabled; }
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(28) };
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = entry is null ? "Add hosts entry" : "Edit hosts entry", FontSize = 22, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 18) });
        AddField(panel, "IP ADDRESS", _address, "127.0.0.1"); AddField(panel, "HOSTNAME(S)", _hosts, "example.local api.example.local"); AddField(panel, "COMMENT  (OPTIONAL)", _comment, "Development environment"); panel.Children.Add(_enabled);
        var buttons = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 23, 0, 0) };
        var cancel = new System.Windows.Controls.Button { Content = "Cancel", Padding = new Thickness(15, 9, 15, 9), Margin = new Thickness(0, 0, 9, 0), IsCancel = true };
        var save = new System.Windows.Controls.Button { Content = "Save entry", Padding = new Thickness(16, 9, 16, 9), Background = new SolidColorBrush(Color.FromRgb(79, 107, 237)), Foreground = Brushes.White, BorderThickness = new Thickness(0), IsDefault = true };
        save.Click += (_, _) => { if (Validate()) { DialogResult = true; Close(); } };
        buttons.Children.Add(cancel); buttons.Children.Add(save); panel.Children.Add(buttons); Content = panel;
    }
    private static void AddField(System.Windows.Controls.Panel panel, string label, System.Windows.Controls.TextBox box, string hint)
    {
        panel.Children.Add(new System.Windows.Controls.TextBlock { Text = label, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(116, 128, 153)), Margin = new Thickness(0, 5, 0, 6) });
        box.Height = 36; box.Padding = new Thickness(9, 7, 9, 5); box.FontSize = 13; box.BorderBrush = new SolidColorBrush(Color.FromRgb(220, 225, 234)); box.BorderThickness = new Thickness(1); box.ToolTip = hint; panel.Children.Add(box);
    }
    private bool Validate()
    {
        if (!System.Net.IPAddress.TryParse(Address, out _)) { MessageBox.Show(this, "Enter a valid IPv4 or IPv6 address.", "Check address", MessageBoxButton.OK, MessageBoxImage.Information); return false; }
        if (Hostnames.Length == 0 || Hostnames.Split(' ').Any(h => !Regex.IsMatch(h, @"^(?=.{1,253}$)([a-zA-Z0-9_](?:[a-zA-Z0-9_-]{0,61}[a-zA-Z0-9_])?)(\.([a-zA-Z0-9_](?:[a-zA-Z0-9_-]{0,61}[a-zA-Z0-9_])?))*\.?$")))
        { MessageBox.Show(this, "Enter one or more valid hostnames separated by spaces.", "Check hostname", MessageBoxButton.OK, MessageBoxImage.Information); return false; }
        if (Comment.Contains('#') || Comment.Contains('\r') || Comment.Contains('\n')) { MessageBox.Show(this, "Comments can't contain # or line breaks.", "Check comment", MessageBoxButton.OK, MessageBoxImage.Information); return false; }
        return true;
    }
}
