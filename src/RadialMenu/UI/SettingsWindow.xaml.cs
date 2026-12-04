using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using RadialMenu.Config;

namespace RadialMenu.UI;

public partial class SettingsWindow : Window
{
    private const double PreviewPad = 12;

    private readonly AppConfig working;
    private readonly Action<AppConfig> apply;
    private bool dirty;
    private bool closeWithoutPrompt;
    private Point dragStart;
    private MenuItemConfig? dragItem;

    public SettingsWindow(AppConfig config, Action<AppConfig> apply)
    {
        InitializeComponent();
        working = config;
        this.apply = apply;
        DataContext = working;

        working.PropertyChanged += (_, _) => Changed();
        working.Items.CollectionChanged += Items_CollectionChanged;
        foreach (var item in working.Items) item.PropertyChanged += Item_PropertyChanged;

        if (working.Items.Count > 0) ItemsList.SelectedIndex = 0;
        UpdateButtons();
        RefreshPreview();
        dirty = false;
        UpdateTitle();

        Closing += OnClosing;
    }

    public void CloseWithoutPrompt()
    {
        closeWithoutPrompt = true;
        Close();
    }

    private void Changed()
    {
        dirty = true;
        UpdateTitle();
        UpdateButtons();
        RefreshPreview();
    }

    private void UpdateTitle() => Title = dirty ? "RadialMenu — настройки *" : "RadialMenu — настройки";

    private void Items_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (MenuItemConfig item in e.OldItems) item.PropertyChanged -= Item_PropertyChanged;
        if (e.NewItems is not null)
            foreach (MenuItemConfig item in e.NewItems) item.PropertyChanged += Item_PropertyChanged;
        Changed();
    }

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e) => Changed();

    private void RefreshPreview()
    {
        double outer = working.OuterRadius;
        Preview.Items = working.Items.Select(IconResolver.ToVisual).ToList();
        Preview.OuterRadius = outer;
        Preview.DeadZone = Math.Min(working.DeadZoneRadius, outer * 0.6);
        Preview.Width = Preview.Height = 2 * (outer + PreviewPad);
        Preview.Highlighted = ItemsList.SelectedIndex;
        Preview.InvalidateVisual();
    }

    private void UpdateButtons()
    {
        AddButton.IsEnabled = working.Items.Count < AppConfig.MaxItems;
        RemoveButton.IsEnabled = working.Items.Count > AppConfig.MinItems && ItemsList.SelectedItem is not null;
        EditorPanel.IsEnabled = ItemsList.SelectedItem is not null;
    }

    private void ItemsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        Preview.Highlighted = ItemsList.SelectedIndex;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (working.Items.Count >= AppConfig.MaxItems) return;
        var item = new MenuItemConfig { Label = "Новый пункт", Action = ActionKind.Url, Url = "https://" };
        int index = ItemsList.SelectedIndex >= 0 ? ItemsList.SelectedIndex + 1 : working.Items.Count;
        working.Items.Insert(index, item);
        ItemsList.SelectedItem = item;
        ItemsList.ScrollIntoView(item);
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is not MenuItemConfig item || working.Items.Count <= AppConfig.MinItems) return;
        int index = ItemsList.SelectedIndex;
        working.Items.Remove(item);
        ItemsList.SelectedIndex = Math.Min(index, working.Items.Count - 1);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void Down_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        int i = ItemsList.SelectedIndex;
        int j = i + delta;
        if (i < 0 || j < 0 || j >= working.Items.Count) return;
        var item = working.Items[i];
        working.Items.Move(i, j);
        ItemsList.SelectedItem = item;
    }

    // --- Перетаскивание ---

    private void ItemsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        dragStart = e.GetPosition(null);
        dragItem = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as MenuItemConfig;
    }

    private void ItemsList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (dragItem is null || e.LeftButton != MouseButtonState.Pressed) return;
        var diff = e.GetPosition(null) - dragStart;
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var item = dragItem;
        dragItem = null;
        DragDrop.DoDragDrop(ItemsList, item, DragDropEffects.Move);
    }

    private void ItemsList_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(MenuItemConfig)) is not MenuItemConfig source) return;
        var target = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as MenuItemConfig;
        int from = working.Items.IndexOf(source);
        int to = target is null ? working.Items.Count - 1 : working.Items.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return;
        working.Items.Move(from, to);
        ItemsList.SelectedItem = source;
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    // --- Выбор файлов ---

    private void BrowsePath_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is not MenuItemConfig item) return;
        var dlg = new OpenFileDialog
        {
            Title = "Выберите программу или файл",
            Filter = "Программы (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|Все файлы (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        item.Path = dlg.FileName;
        if (string.IsNullOrWhiteSpace(item.Label) || item.Label == "Новый пункт")
            item.Label = Path.GetFileNameWithoutExtension(dlg.FileName);
    }

    private void BrowseIcon_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is not MenuItemConfig item) return;
        var dlg = new OpenFileDialog
        {
            Title = "Выберите изображение",
            Filter = "Изображения (*.png;*.ico;*.jpg;*.jpeg;*.bmp)|*.png;*.ico;*.jpg;*.jpeg;*.bmp|Все файлы (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true) item.IconPath = dlg.FileName;
    }

    // --- Нижние кнопки ---

    private void Apply_Click(object sender, RoutedEventArgs e) => ApplyNow();

    private void ApplyNow()
    {
        dirty = false;
        UpdateTitle();
        working.Normalize();
        IconResolver.ClearCache();
        apply(working.Clone());
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Вернуть пункты меню и общие настройки к значениям по умолчанию?", "RadialMenu",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var defaults = AppConfig.CreateDefault();
        working.Trigger = defaults.Trigger;
        working.HoldThresholdMs = defaults.HoldThresholdMs;
        working.OuterRadius = defaults.OuterRadius;
        working.DeadZoneRadius = defaults.DeadZoneRadius;
        working.ShowMedia = defaults.ShowMedia;
        working.Items.Clear();
        foreach (var item in defaults.Items) working.Items.Add(item);
        ItemsList.SelectedIndex = 0;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ConfigStore.Directory);
        Process.Start(new ProcessStartInfo(ConfigStore.Directory) { UseShellExecute = true })?.Dispose();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closeWithoutPrompt || !dirty) return;
        var answer = MessageBox.Show(this, "Применить изменения перед закрытием?", "RadialMenu",
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Cancel) e.Cancel = true;
        else if (answer == MessageBoxResult.Yes) ApplyNow();
    }
}
