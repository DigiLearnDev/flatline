using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace ProgresLista;

/// <summary>
/// Rozbalená záložka (Hotovo, Running) a sloupce subsessions napravo od ní, do libovolné hloubky.
/// Záložka se otevře najetím myší na její štítek a zavře se, když myš chvíli není nad štítkem
/// ani nad žádným jejím sloupcem. Najetí na umbrellu v kterémkoli sloupci otevře vpravo další
/// sloupec s jejími přímými subsessions a zavře hlubší sloupce, které k ní nepatří.
/// </summary>
public sealed class TabMenu
{
    /// <summary>Kolikrát po sobě (à 200 ms) smí být myš mimo, než se záložka zavře.</summary>
    private const int GraceTicks = 3;

    private readonly FrameworkElement _chip;
    private readonly Popup _root;
    private readonly ItemsControl _rootItems;
    /// <summary>Sloupec subsessions: Popup a seznam v něm.</summary>
    public sealed record Column(Popup Popup, ItemsControl Items);

    private readonly Func<Column> _newColumn;
    private readonly List<Column> _columns = new();
    private readonly DispatcherTimer _leave;
    private int _away;

    public TabMenu(FrameworkElement chip, Popup root, ItemsControl rootItems, Func<Column> newColumn)
    {
        _chip = chip;
        _root = root;
        _rootItems = rootItems;
        _newColumn = newColumn;
        _root.Closed += (_, _) => CloseColumnsFrom(0);
        _leave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _leave.Tick += (_, _) => CheckMouse();
    }

    public bool IsOpen => _root.IsOpen;

    public void Open()
    {
        _away = 0;
        _root.IsOpen = true;
        _leave.Start();
    }

    public void Close()
    {
        _leave.Stop();
        _root.IsOpen = false;
    }

    /// <summary>Patří položka do této záložky (do kteréhokoli jejího sloupce)?</summary>
    public bool Contains(SessionView v) => LevelOf(v) >= 0;

    /// <summary>Najetí na položku: vpravo od jejího sloupce ukáže její subsessions (nebo nic).</summary>
    public void Hover(SessionView v, FrameworkElement item)
    {
        int level = LevelOf(v);
        if (level < 0) return;
        CloseColumnsFrom(v.Children.Count > 0 ? level + 1 : level);
        if (v.Children.Count == 0) return;
        while (_columns.Count <= level) _columns.Add(_newColumn());
        var (popup, items) = _columns[level];
        items.ItemsSource = v.Children;
        popup.Tag = v.Status.Session_id;
        popup.PlacementTarget = item;
        popup.IsOpen = true;
    }

    /// <summary>
    /// Po obnovení lišty mají sloupce nové položky; každý otevřený sloupec ukáže čerstvé subsessions
    /// téže umbrelly a přichytí se k její nové položce. Sloupec, jehož umbrella zmizela, se zavře i s hlubšími.
    /// </summary>
    public void Refresh()
    {
        if (!_root.IsOpen) return;
        var parent = _rootItems;
        for (int i = 0; i < _columns.Count && _columns[i].Popup.IsOpen; i++)
        {
            var (column, items) = _columns[i];
            int index = i;
            var v = parent.Items.OfType<SessionView>().FirstOrDefault(x => x.Status.Session_id == (string?)column.Tag);
            if (v == null || v.Children.Count == 0) { CloseColumnsFrom(i); return; }
            items.ItemsSource = v.Children;
            var source = parent;
            // Položky vznikly znovu; sloupec se po vykreslení přichytí k nové položce umbrelly.
            source.Dispatcher.BeginInvoke(() =>
            {
                if (!column.IsOpen) return;
                if (source.ItemContainerGenerator.ContainerFromItem(v) is FrameworkElement c && c.IsVisible)
                {
                    column.PlacementTarget = c;
                    column.HorizontalOffset += 0.01;   // přinutí Popup přepočítat polohu
                    column.HorizontalOffset -= 0.01;
                }
                else CloseColumnsFrom(index);
            }, DispatcherPriority.Loaded);
            parent = items;
        }
    }

    private void CheckMouse()
    {
        if (!_root.IsOpen) { _leave.Stop(); return; }
        bool over = _chip.IsMouseOver || _root.Child.IsMouseOver
            || _columns.Any(c => c.Popup.IsOpen && c.Popup.Child.IsMouseOver);
        _away = over ? 0 : _away + 1;
        if (_away >= GraceTicks) Close();
    }

    /// <summary>0 = seznam záložky, k = k-tý sloupec subsessions; −1 = položka sem nepatří.</summary>
    private int LevelOf(SessionView v)
    {
        if (_rootItems.Items.Contains(v)) return 0;
        for (int i = 0; i < _columns.Count; i++)
            if (_columns[i].Popup.IsOpen && _columns[i].Items.Items.Contains(v)) return i + 1;
        return -1;
    }

    private void CloseColumnsFrom(int index)
    {
        for (int i = index; i < _columns.Count; i++) _columns[i].Popup.IsOpen = false;
    }

}
