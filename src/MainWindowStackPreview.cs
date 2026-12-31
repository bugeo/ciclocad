using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using CicloCAD.Geometry;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>
/// Anteprima di «Ottimizza»: mentre si scrive, lo stack sulla mappa segue i valori del riquadro. Il progetto com'era resta da parte:
/// confermando i valori si applicano a quello (un passo solo da annullare), chiudendo senza confermare torna quello.
/// </summary>
public partial class MainWindow
{
    sealed class StackPreview(MainWindow win, int stackId)
    {
        readonly string _base = win.Snapshot();
        readonly int? _selected = win._ed.Selected?.Id;
        readonly string _message = win._ed.Message;
        readonly (double, double, double) _view = win.Map.View;
        (double, double, double)? _moved;   // la vista scelta da Reveal
        readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
        Project _project = win._ed.Project;
        Action? _next; bool _done;

        /// <summary>Il progetto è stato sostituito da fuori (per esempio riaperto perché cambiato su disco): l'anteprima non vale più.</summary>
        public bool Lost => !ReferenceEquals(_project, win._ed.Project);

        public void Start()
        {
            win._ed.Previewing = true;
            _timer.Tick += (_, _) => { _timer.Stop(); var n = _next; _next = null; n?.Invoke(); };
        }

        /// <summary>Aggiorna la mappa appena si smette per un attimo di scrivere.</summary>
        public void Later(Func<(List<Editor.StackRow> rows, Dictionary<ElementType, double> mins, double dist)?> read, Action<List<int>> made)
        {
            if (_done) return;
            _next = () => { if (read() is { } v) made(Show(v.rows, v.mins, v.dist)); };
            _timer.Stop(); _timer.Start();
        }

        /// <summary>Mostra le righe sulla mappa; restituisce gli id degli elementi, da sinistra a destra.</summary>
        List<int> Show(List<Editor.StackRow> rows, Dictionary<ElementType, double> mins, double dist)
        {
            if (_done || Lost) return new();
            var ed = win._ed;
            // un elemento tolto e poi rimesso non c'è più: si riparte dal progetto com'era
            if (rows.Any(r => r.Id != 0 && ed.Project.Find(r.Id) == null)) Back();
            if (ed.Project.Find(stackId) is not { } st) return new();
            ed.ApplyStackRows(st, rows.Select(r => r.Id != 0 && ed.Project.Find(r.Id) == null ? r with { Id = 0 } : r).ToList(), true, mins, dist);
            return StackCalc.Items(ed.Project, st).Select(e => e.Id).ToList();
        }

        /// <summary>Lo stack sulla mappa, con gli ultimi valori scritti, è diverso da com'era.</summary>
        public bool Changed()
        {
            if (_done || Lost) return false;
            _timer.Stop(); var n = _next; _next = null; n?.Invoke();
            return win.Snapshot() != _base;
        }

        void Back() { win.Restore(_base); _project = win._ed.Project; }

        /// <summary>Porta lo stack nella parte di mappa che il riquadro non copre, se non si vede già tutto lì.</summary>
        public void Reveal(double covered)
        {
            if (Lost || win._ed.Project.Find(stackId) is not { Stack: { } lay }) return;
            var map = win.Map; var c = map.Covered;
            var free = new Thickness(c.Left + 30, c.Top + 20, c.Right + 30, Math.Clamp(covered + 20, c.Bottom, Math.Max(c.Bottom, map.Bounds.Height - c.Top - 100)));
            var pts = lay.Rungs.SelectMany(r => new[] { r.P, r.Q }).ToList();
            var room = new Rect(map.Bounds.Size).Deflate(free);
            if (pts.Any(p => !room.Contains(map.ToScreen(p)))) { map.FitPoints(pts, free); _moved = map.View; }
        }

        /// <summary>Fine: con rows restano i valori confermati, senza torna tutto com'era.</summary>
        public void End(List<Editor.StackRow>? rows, bool optimize, Dictionary<ElementType, double>? mins, double? dist)
        {
            if (_done) return;
            _done = true; _timer.Stop();
            var ed = win._ed; ed.Previewing = false;
            if (Lost) return;
            bool changed = win.Snapshot() != _base;
            if (changed) Back();
            if (_moved is { } m && win.Map.View == m) win.Map.View = _view;   // se nel frattempo la mappa è stata spostata, resta lì
            if (rows != null && ed.Project.Find(stackId) is { } st) 
            {
                // gli elementi nuovi dell'anteprima non ci sono più: si creano adesso
                ed.ApplyStackRows(st, rows.Select(r => r.Id != 0 && ed.Project.Find(r.Id) == null ? r with { Id = 0 } : r).ToList(), optimize, mins, dist); return;
            }
            ed.Selected = _selected is { } id ? ed.Project.Find(id) : null;
            ed.Message = changed ? "Modifiche non confermate: lo stack è tornato com'era." : _message;
            ed.NotifyAll();
        }
    }
}
