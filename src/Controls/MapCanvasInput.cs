using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD.Controls;

/// <summary>Vista planimetrica: mouse e rotellina.</summary>
public partial class MapCanvas
{
    // ───────────── input ─────────────

    RoadMarking? _dragMark; V2? _markLast; bool _markMoved;
    Maneuver? _dragMan; V2? _manLast; bool _manMoved; int _dragManV = -1; bool _manVMoved;
    int _dragPoint = -1; bool _pointMoved;
    Editor.FeatureHit? _hoverFeature;
    Driveway? _dragDrive; V2? _driveLast; bool _driveMoved; int _dragPost = -1; bool _postMoved;
    int _dragCross = -1; bool _crossMoved;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var ed = _ed; if (ed == null) return;
        var pt = e.GetCurrentPoint(this);
        var sp = pt.Position; var w = ToWorld(sp);
        _lastScreen = sp;
        if (RotPressed(e, sp)) return;   // «Ruota»: trascinando l'asticella gira la mappa

        if (pt.Properties.IsRightButtonPressed && e.ClickCount == 2)
        {
            var up = ToWorld(new Point(sp.X, sp.Y - 50)) - w;
            StreetViewRequested?.Invoke(w, Math.Atan2(up.X, up.Y) * 180 / Math.PI);
            e.Handled = true; return;
        }
        if (pt.Properties.IsMiddleButtonPressed || pt.Properties.IsRightButtonPressed)
        {
            _panLast = sp; e.Pointer.Capture(this); return;
        }
        if (!pt.Properties.IsLeftButtonPressed) return;
        // con «Ottimizza» aperto la mappa si sposta e si ingrandisce, ma il disegno si cambia solo da lì
        if (ed.Previewing) { _panLast = sp; e.Pointer.Capture(this); return; }
        if (NotePressed(e, sp, w)) return;

        switch (ed.Mode)
        {
            case Mode.Trace:
                if (ed.SideChoosing)
                {
                    if (HitSideArrow(ed, sp) is int sk) { _hoverSide = null; ed.ChooseSide(sk); }
                    else { _panLast = sp; e.Pointer.Capture(this); }   // fuori dalle frecce si può spostare la mappa
                    break;
                }
                if (e.ClickCount >= 2) ed.TraceFinish();
                else ed.TraceClick(w, Tol);
                break;
            case Mode.SetWidth:
                _panLast = sp; e.Pointer.Capture(this);
                break;
            case Mode.PickVar:
                ed.ClickVar(w);
                break;
            case Mode.PickSection:
                ed.ClickSection(w, Tol);
                break;
            case Mode.PlaceManeuver:
                ed.ManeuverClick(ed.SnapOn && ed.FindSnap(w, Tol) is { } msn2 ? msn2.P : w, e.ClickCount >= 2);
                break;
            case Mode.HideFeatures:
                ed.ToggleFeatureAt(w, Tol);
                InvalidateBackground();
                break;
            case Mode.PlacePoint when ed.PickingJunction:
                ed.JunctionClick(w, Tol, e.ClickCount >= 2);
                break;
            case Mode.Join:
                ed.JoinClick(w, Tol);
                break;
            case Mode.Cut:
                ed.CutClick(ed.SnapOn && ed.FindSnap(w, Tol) is { } ctsn ? ctsn.P : w);
                break;
            case Mode.PlacePoint:
                ed.PointClick(ed.SnapOn && ed.FindSnap(w, Tol) is { } ptsn ? ptsn.P : w);
                break;
            case Mode.PlaceDriveway:
                ed.DrivewayClick(ed.SnapOn && ed.FindSnap(w, Tol) is { } dsn ? dsn.P : w);
                break;
            case Mode.PlaceMarking:
                ed.MarkingClick(ed.SnapOn && ed.FindSnap(w, Tol) is { } msn ? msn.P : w, e.ClickCount >= 2);
                break;
            case Mode.EditLine:
            {
                // freccia a un capo: si sceglie da quale nodo dell'ultima (o della prima) vertebra proseguire
                if (EndArrowsOn(ed) && HitEndArrow(ed, sp) is var hae && hae != 0) { _hoverArrow = 0; ed.StartExtendPickEnd(hae); return; }
                // pulsante S / I a metà del tratto dell'interasse: curva dolce / di nuovo dritto
                foreach (var si in ed.SmoothIcons())
                {
                    var d = ToScreen(si.at) - sp;
                    if (d.X * d.X + d.Y * d.Y <= 13 * 13) { ed.ToggleSmoothAt(si.i); return; }
                }
                // clic sulla calamita: segui il bordo dell'altro elemento / sgancia
                foreach (var fi in ed.FollowIcons())
                {
                    var d = ToScreen(fi.at) - sp;
                    if (d.X * d.X + d.Y * d.Y <= 13 * 13) { ed.ToggleFollowSide(fi.i); return; }
                }
                // proseguimento: ogni clic aggiunge un punto, un clic su un nodo della vertebra di testa cambia la linea da cui
                // si prosegue; il doppio clic (anche sul nodo centrale) finisce, senza rendere curvo il punto
                if (ed.EditExtend != 0)
                {
                    if (e.ClickCount >= 2) ed.FinishExtend();
                    else if (ed.SwitchExtendNode(w, Tol)) { }
                    else if (ed.HitDrawnNode(w, Tol) is var dn and >= 0)
                    {
                        // clic su un nodo del tracciato (non della vertebra di testa): «Modifica linea» con quel punto
                        ed.DrawToEditLineAt(dn);
                    }
                    else if (ed.HitsDrawnElement(w, Tol))
                    {
                        // clic sull'elemento (non sui tre nodi della testa): fine del disegno, si passa a «Modifica linea»
                        ed.DrawToEditLine();
                    }
                    else ed.ExtendClick(w, Tol);
                    return;
                }
                if (ed.HitCurveHandle(w, Tol) is { } hh) { _dragHandle = hh; e.Pointer.Capture(this); return; }
                // nodo di bordo della vertebra: trascinato sposta tutta la vertebra, con la sua larghezza
                if (ed.ExtendPicking) { ed.PickExtendFrom(w, Tol); return; }
                if (ed.EditExtend == 0 && ed.HitAxisSide(w, Tol) is { } hs)
                {
                    ed.StartAxisSide(hs.i, hs.sd); _dragAxisSide = true; e.Pointer.Capture(this); return;
                }
                int kp = ed.HitKeyPoint(w, Tol);
                if (kp >= 0 && e.ClickCount >= 2) { ed.ToggleCurve(kp); return; }
                if (kp >= 0)
                {
                    ed.SelectKeyPoint(kp);
                    _dragKey = kp; e.Pointer.Capture(this);
                    return;
                }
                // doppio clic sulla linea: nuovo punto (con l'interasse, una nuova vertebra)
                if (e.ClickCount >= 2 && ed.InsertKeyPoint(w, Tol)) { _dragKey = ed.EditSel; e.Pointer.Capture(this); return; }
                ed.SelectKeyPoint(-1);
                // clic fuori dalla linea e dall'elemento (senza trascinare): si torna alla modifica dell'elemento
                _exitEditFrom = null;   // un clic fuori non chiude la modifica: si esce con «Fine modifica»
                _panLast = sp; e.Pointer.Capture(this);
                break;
            }
            case Mode.Idle:
                if (ed.PickType != null) { ed.PickAt(w, true); return; }   // scelta dei poligoni per «Aggiungi elemento»
                if (ed.AssignGroup != 0) { ed.AssignAt(w); return; }   // aggiunta di elementi a un blocco
                if (HitPhoto(sp) is { } ph) { PhotoClicked?.Invoke(ph); return; }
                if (HitStackArrow(sp) is { } sa) { _hoverStackArrow = null; StackContinueRequested?.Invoke(sa); e.Handled = true; return; }
                if (HitStackBtn(sp) is { } sb) { StackAddRequested?.Invoke(_stackBtns[sb].side, _stackBtns[sb].index); e.Handled = true; return; }
                if (HitSideBtn(sp) is { } sideLeft) { AddSideRequested?.Invoke(sideLeft); e.Handled = true; return; }
                if (ed.HitCrossVertex(w, 7 / _s) is var cv and >= 0)
                {
                    if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)) { ed.RemoveCrossVertex(cv); return; }
                    _dragCross = cv; e.Pointer.Capture(this); return;
                }
                if (e.ClickCount >= 2 && ed.InsertCrossVertex(w, 7 / _s) is var nv and >= 0) { _dragCross = nv; e.Pointer.Capture(this); return; }
                if (ed.HitManeuverVertex(w, 7 / _s) is var mv and >= 0)
                {
                    if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)) { ed.RemoveManeuverVertex(mv); return; }
                    _dragManV = mv; e.Pointer.Capture(this); return;
                }
                if (e.ClickCount >= 2 && ed.InsertManeuverVertex(w, 6 / _s) is var mn and >= 0) { _dragManV = mn; e.Pointer.Capture(this); return; }
                if (ed.HitManeuver(w, 5 / _s) is { } hman) { ed.SelectManeuver(hman); _dragMan = hman; _manLast = w; _manMoved = false; e.Pointer.Capture(this); return; }
                if (ed.HitDrivewayHandle(w, 8 / _s) is var dp and >= 0) { _dragPost = dp; e.Pointer.Capture(this); return; }
                if (ed.HitPointHandle(w, 7 / _s) is var pth and >= 0) { _dragPoint = pth; _pointMoved = false; e.Pointer.Capture(this); return; }
                if (ed.HitDriveway(w, 4 / _s) is { } hd) { ed.SelectDriveway(hd); _dragDrive = hd; _driveLast = w; _driveMoved = false; e.Pointer.Capture(this); return; }
                if (ed.HitMarking(w, 2 / _s) is { } hm) { ed.SelectMarking(hm); _dragMark = hm; _markLast = w; _markMoved = false; e.Pointer.Capture(this); return; }
                if (ed.HitSectionEnd(w, Tol) is var se and >= 0) { _dragSecEnd = se; e.Pointer.Capture(this); return; }
                if ((ShowSections ? ed.HitSection(w, Tol) : null) is { } sec) { ed.SelectSection(sec); return; }
                if (ed.HitVarHandle(w, Tol) is { } vh) { _dragVar = vh; ed.VarSel = vh.i; e.Pointer.Capture(this); ed.NotifyRedraw(); return; }
                int cp = ed.HitCp(w, Tol);
                if (cp >= 0)
                {
                    if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { ed.RemoveCp(cp); return; }
                    ed.DragCp = cp; _dragging = true; e.Pointer.Capture(this); ed.NotifyRedraw();
                    return;
                }
                // bordo di uno stack o di una strada: clic lo seleziona (trascinando si sposta la mappa), doppio clic ne modifica le linee
                if (e.KeyModifiers == KeyModifiers.None && HitStackBand(ed, w) is { } sk0)
                {
                    if (!ReferenceEquals(ed.Selected, sk0)) ed.Select(sk0);
                    if (e.ClickCount >= 2) { if (ed.EditableLine() != null) ed.StartEditLine(); return; }
                    _panLast = sp; e.Pointer.Capture(this); break;
                }
                if (e.ClickCount >= 2 && ed.TryAddCp(w, Tol)) { _dragging = true; e.Pointer.Capture(this); return; }
                // Maiusc o Ctrl (⌘) + clic: sugli elementi disegnati si scelgono per i gruppi («Crea gruppo», «Aggiungi a gruppo»),
                // sui poligoni della mappa (aree senza elementi) si scelgono le aree per «Crea elemento»
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
                {
                    if (ed.ElementAt(w) is { IsRoad: false }) ed.ToggleGroupSel(w); else ed.PickAt(w, true);
                    return;
                }
                if (e.ClickCount >= 2)
                {
                    // doppio clic su un elemento: modifica della sua linea o del suo contorno; altrove: scelta di un'area
                    if (ed.ElementAt(w) is { IsRoad: false } hit) { ed.Select(hit); if (ed.EditableLine() != null) ed.StartEditLine(); return; }
                    ed.PickAt(w, false); return;
                }
                // con un elemento selezionato il trascinamento sposta la mappa; un clic (senza trascinare) sceglie ciò che c'è sotto
                if (ed.Selected != null) { _selectFrom = (sp, w); _panLast = sp; e.Pointer.Capture(this); break; }
                ed.SelectAt(w);
                if (ed.Selected == null) { _panLast = sp; e.Pointer.Capture(this); }
                break;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var ed = _ed; if (ed == null) return;
        var sp = e.GetPosition(this);
        if (RotMoved(sp)) return;
        var w = ToWorld(sp);
        ed.Mouse = w;
        PointerWorldMoved?.Invoke(w);

        if (_stroke != null)
        {
            if (V2.Dist(_stroke[^1], w) * _s > 2) { _stroke.Add(w); InvalidateVisual(); }
            return;
        }
        if (_panLast is { } last)
        {
            var d = sp - last;
            double rx = d.X / _s, ry = -d.Y / _s, c = Cos, sn = Sin;
            _cx -= rx * c + ry * sn; _cy -= -rx * sn + ry * c;
            _panLast = sp;
            InvalidateVisual();
            return;
        }
        if (_dragging) { ed.MoveCp(w); return; }
        if (_dragCross >= 0) { _crossMoved = true; ed.MoveCrossVertex(_dragCross, ed.SnapOn && ed.FindSnap(w, Tol) is { } cs ? cs.P : w, false); InvalidateVisual(); return; }
        if (_dragManV >= 0) { _manVMoved = true; ed.MoveManeuverVertex(_dragManV, ed.SnapOn && ed.FindSnap(w, Tol) is { } mps ? mps.P : w, false); InvalidateVisual(); return; }
        if (_dragMan is { } dm2 && _manLast is { } ml2) { ed.MoveManeuver(dm2, w - ml2, false); _manLast = w; _manMoved = true; InvalidateVisual(); return; }
        if (_dragPoint >= 0) { _pointMoved = true; ed.MovePointHandle(_dragPoint, _dragPoint == 0 && ed.SnapOn && ed.FindSnap(w, Tol) is { } pps0 ? pps0.P : w, false); InvalidateVisual(); return; }
        if (_dragPost >= 0) { _postMoved = true; ed.MoveDrivewayHandle(_dragPost, _dragPost <= 1 && ed.SnapOn && ed.FindSnap(w, Tol) is { } ps ? ps.P : w, false); InvalidateVisual(); return; }
        if (_dragDrive is { } dd && _driveLast is { } dl0) { ed.MoveDriveway(dd, w - dl0, false); _driveLast = w; _driveMoved = true; InvalidateVisual(); return; }
        if (_dragMark is { } dm && _markLast is { } ml) { ed.MoveMarking(dm, w - ml, false); _markLast = w; _markMoved = true; InvalidateVisual(); return; }
        if (_dragVar is { } dv) { ed.MoveVarHandle(dv.i, dv.end, w, false); InvalidateVisual(); return; }
        if (_dragSecEnd >= 0) { ed.MoveSectionEnd(_dragSecEnd, w, Tol, false); InvalidateVisual(); return; }
        if (_dragAxisSide) { ed.MoveAxisSide(w, Tol, false); InvalidateVisual(); return; }
        if (_dragKey >= 0) { _keyMoved = true; ed.MoveKeyPoint(_dragKey, w, Tol, false); InvalidateVisual(); return; }
        if (_dragHandle is { } dh) { ed.MoveCurveHandle(dh.i, dh.sign, w, false); InvalidateVisual(); return; }

        switch (ed.Mode)
        {
            case Mode.Trace when ed.SideChoosing:
                {
                    var hk = HitSideArrow(ed, sp);
                    if (hk != _hoverSide) { _hoverSide = hk; InvalidateVisual(); }
                    ed.Snap = null;
                    Cursor = hk != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                }
                break;
            case Mode.Trace when ed.NearFirst(w, Tol):
                // poligono: vicino al primo punto la linea si attacca a lui (un clic chiude)
                ed.Snap = new SnapInfo(ed.TracePts[0], null, -1, 0, true);
                break;
            case Mode.Trace:
                ed.Snap = ed.FindSnap(w, Tol);
                break;
            case Mode.PickSection:
                ed.Snap = null;
                Cursor = ed.SectionElementAt(w) != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                break;
            case Mode.PlaceManeuver:
            case Mode.PlaceDriveway:
            case Mode.HideFeatures:
                Cursor = new Cursor(StandardCursorType.Hand);
                _hoverFeature = ed.FeatureAt(w, Tol);
                InvalidateVisual();
                break;
            case Mode.Join:
                ed.Snap = null; ed.JoinHoverAt(w, Tol);
                Cursor = ed.JoinHover != null ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                break;
            case Mode.Cut:
                Cursor = new Cursor(StandardCursorType.Cross);
                ed.Snap = ed.SnapOn ? ed.FindSnap(w, Tol) : null;
                InvalidateVisual();
                break;
            case Mode.PlacePoint when ed.PickingJunction:
                Cursor = new Cursor(StandardCursorType.Hand);
                ed.Snap = null;
                ed.JunctionHoverAt(w, Tol);
                break;
            case Mode.PlacePoint:
                Cursor = new Cursor(StandardCursorType.Cross);
                ed.Snap = ed.SnapOn ? ed.FindSnap(w, Tol) : null;
                break;
            case Mode.PlaceMarking:
                Cursor = new Cursor(StandardCursorType.Cross);
                ed.Snap = ed.PlacingKind == MarkingKind.Pedonale && ed.SnapOn ? ed.FindSnap(w, Tol) : null;
                break;
            case Mode.EditLine:
                {
                    int ha = EndArrowsOn(ed) ? HitEndArrow(ed, sp) : 0;
                    if (ha != _hoverArrow) { _hoverArrow = ha; InvalidateVisual(); }
                    if (ha != 0) { Cursor = new Cursor(StandardCursorType.Hand); break; }
                }
                if (ed.ExtendPicking) { Cursor = new Cursor(StandardCursorType.Hand); break; }
                ed.Snap = ed.EditExtend != 0 ? ed.FindSnap(w, Tol) : null;
                Cursor = ed.HitKeyPoint(w, Tol) >= 0 || ed.EditExtend == 0 && ed.HitAxisSide(w, Tol) != null ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
                break;
            case Mode.Idle:
                _hoverAddSide = HitSideBtn(sp); _hoverStackArrow = HitStackArrow(sp); _hoverStackBtn = _hoverStackArrow != null ? null : HitStackBtn(sp);
                Cursor = _hoverAddSide != null || _hoverStackArrow != null || _hoverStackBtn != null || HitPhoto(sp) != null || (ShowSections ? ed.HitSection(w, Tol) : null) != null ? new Cursor(StandardCursorType.Hand)
                    : ed.HitPointHandle(w, 7 / _s) >= 0 || ed.HitCrossVertex(w, 7 / _s) >= 0 || ed.HitMarking(w, 2 / _s) != null || ed.HitDrivewayHandle(w, 8 / _s) >= 0 || ed.HitManeuverVertex(w, 7 / _s) >= 0 || ed.HitManeuver(w, 5 / _s) != null || ed.HitDriveway(w, 4 / _s) != null ? new Cursor(StandardCursorType.SizeAll) : ed.HitSectionEnd(w, Tol) >= 0 || ed.HitVarHandle(w, Tol) != null || ed.HitCp(w, Tol) >= 0 ? new Cursor(StandardCursorType.SizeAll) : Cursor.Default;
                _hoverStack = Cursor == Cursor.Default && ed.PickType == null && ed.AssignGroup == 0 ? HitStackBand(ed, w) : null;
                if (_hoverStack != null) Cursor = new Cursor(StandardCursorType.Hand);
                break;
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (RotReleased(e)) return;
        _panLast = null;
        if (_exitEditFrom is { } xf && _ed is { Mode: Mode.EditLine } ex)
        {
            var d = e.GetPosition(this) - xf;
            if (Math.Abs(d.X) + Math.Abs(d.Y) < 5) ex.FinishEditLine();
        }
        _exitEditFrom = null;
        if (_selectFrom is { } sf && _ed is { Mode: Mode.Idle } es)
        {
            var d = e.GetPosition(this) - sf.sp;
            if (Math.Abs(d.X) + Math.Abs(d.Y) < 5) es.SelectAt(sf.w);
        }
        _selectFrom = null;
        if (_stroke != null && _ed != null)
        {
            var st = _stroke; _stroke = null;
            _ed.Project.Annotations.Add(new Annotation { Pts = PL.Simplify(st, 0.5 / _s), Color = NoteColor, Size = PenSize });
            _ed.NotifyAll();
        }
        if (_dragging && _ed != null) { _ed.DragCp = -1; _ed.NotifyAll(); }
        if (_dragMark != null && _ed != null && _markMoved) _ed.MoveMarking(_dragMark, new V2(0, 0), true);
        _dragMark = null; _markLast = null; _markMoved = false;
        if (_dragDrive != null && _ed != null && _driveMoved) _ed.MoveDriveway(_dragDrive, new V2(0, 0), true);
        _dragDrive = null; _driveLast = null; _driveMoved = false;
        if (_dragMan != null && _ed != null && _manMoved) _ed.MoveManeuver(_dragMan, new V2(0, 0), true);
        _dragMan = null; _manLast = null; _manMoved = false;
        if (_dragManV >= 0 && _ed != null) { if (_manVMoved) _ed.MoveManeuverVertex(_dragManV, _ed.SnapOn && _ed.FindSnap(ToWorld(e.GetPosition(this)), Tol) is { } mvs ? mvs.P : ToWorld(e.GetPosition(this)), true); else _ed.NotifyAll(); }
        _dragManV = -1; _manVMoved = false;
        if (_dragPoint >= 0 && _ed != null) { if (_pointMoved) _ed.MovePointHandle(_dragPoint, ToWorld(e.GetPosition(this)) is var pw && _dragPoint == 0 && _ed.SnapOn && _ed.FindSnap(pw, Tol) is { } pps1 ? pps1.P : pw, true); else _ed.NotifyAll(); }
        _dragPoint = -1; _pointMoved = false;
        if (_dragPost >= 0 && _ed != null) { if (_postMoved) _ed.MoveDrivewayHandle(_dragPost, _dragPost <= 1 && _ed.SnapOn && _ed.FindSnap(ToWorld(e.GetPosition(this)), Tol) is { } pps ? pps.P : ToWorld(e.GetPosition(this)), true); else _ed.NotifyAll(); }
        _dragPost = -1; _postMoved = false;
        if (_dragCross >= 0 && _ed != null) { if (_crossMoved) _ed.MoveCrossVertex(_dragCross, _ed.SnapOn && _ed.FindSnap(ToWorld(e.GetPosition(this)), Tol) is { } cs ? cs.P : ToWorld(e.GetPosition(this)), true); else _ed.NotifyAll(); }
        _dragCross = -1; _crossMoved = false;
        _dragging = false;
        if (_dragVar is { } dv && _ed != null) _ed.MoveVarHandle(dv.i, dv.end, ToWorld(e.GetPosition(this)), true);
        _dragVar = null;
        if (_dragSecEnd >= 0 && _ed != null) _ed.MoveSectionEnd(_dragSecEnd, ToWorld(e.GetPosition(this)), Tol, true);
        _dragSecEnd = -1;
        if (_dragKey >= 0 && _ed != null && _keyMoved) _ed.MoveKeyPoint(_dragKey, ToWorld(e.GetPosition(this)), Tol, true);
        _dragKey = -1; _keyMoved = false;
        if (_dragAxisSide && _ed != null) { if (_ed.AxisSideSel != null) _ed.MoveAxisSide(ToWorld(e.GetPosition(this)), Tol, true); _ed.AxisSideSel = null; }
        _dragAxisSide = false;
        if (_dragHandle is { } dh && _ed != null) _ed.MoveCurveHandle(dh.i, dh.sign, ToWorld(e.GetPosition(this)), true);
        _dragHandle = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_ed != null) { _ed.Mouse = null; _ed.Snap = null; }
        PointerWorldMoved?.Invoke(null);
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var sp = e.GetPosition(this);
        var before = ToWorld(sp);
        _s = Math.Clamp(_s * Math.Pow(1.2, e.Delta.Y), 0.01, 2000);
        var after = ToWorld(sp);
        _cx += before.X - after.X; _cy += before.Y - after.Y;
        InvalidateVisual();
        e.Handled = true;
    }
}
