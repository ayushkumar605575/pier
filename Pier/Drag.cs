using System;
using System.Runtime.InteropServices;
using System.Windows;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace Pier;

/// <summary>
/// Dragging something out of Pier. Windows' own function returns only when the program it was dropped on is done with it, and Explorer copies files before
/// it says so, unless the source offers to go on without waiting. WPF's own DragDrop doesn't offer that: all of Pier stood still until a large file was copied.
/// </summary>
internal static class Drag
{
    /// <summary>What was done with it, None if nothing. With a program that takes its time this is only what it is going to do.</summary>
    public static DragDropEffects Out(string format, object what, DragDropEffects may) => Out(new DataObject(format, what), may);
    /// <summary>Files that were copied or cut. Cut ones are offered as Explorer offers them on the clipboard: to be moved, also to another drive, if the target can do that. It then does the moving; Pier never deletes a file for it.</summary>
    public static DragDropEffects Out(Clip c)
    {
        var data = new DataObject(DataFormats.FileDrop, c.Files!.ToArray()); if (c.Cut) data.SetData("Preferred DropEffect", new System.IO.MemoryStream(new byte[] { (byte)DragDropEffects.Move, 0, 0, 0 })); return Out(data, DragDropEffects.Copy | DragDropEffects.Link | (c.Cut ? DragDropEffects.Move : DragDropEffects.None));
    }
    private static DragDropEffects Out(DataObject what, DragDropEffects may) =>
        DoDragDrop(new Parcel(what), new Hand(), (int)may, out int done) == Dropped ? (DragDropEffects)done : DragDropEffects.None; // any other answer: it was called off, or the other program failed

    private const int Dropped = 0x40100, CalledOff = 0x40101, UsualPointer = 0x40102;
    [DllImport("ole32", ExactSpelling = true)] private static extern int DoDragDrop([MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject data, IDropSource source, int may, out int done);

    [ComImport, Guid("00000121-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropSource { [PreserveSig] int QueryContinueDrag(int escape, int keys); [PreserveSig] int GiveFeedback(int effect); }
    /// <summary>IDataObjectAsyncCapability: the program that takes the data may do its work on a thread of its own, after the drop.</summary>
    [ComImport, Guid("3D8B0590-F691-11D2-8EA9-006097DF5BD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUnhurried { void SetAsyncMode(int on); void GetAsyncMode(out int on); void StartOperation(IntPtr none); void InOperation(out int busy); void EndOperation(int result, IntPtr none, int done); }

    private sealed class Hand : IDropSource
    {
        public int QueryContinueDrag(int escape, int keys) { int held = (keys & 1) + (keys >> 1 & 1) + (keys >> 4 & 1); return escape != 0 || held > 1 ? CalledOff : held == 0 ? Dropped : 0; } // as WPF does it
        public int GiveFeedback(int effect) => UsualPointer;
    }
    /// <summary>WPF's data, with the offer added.</summary>
    private sealed class Parcel : ComTypes.IDataObject, IUnhurried
    {
        private readonly ComTypes.IDataObject _in; private int _on = 1; private volatile int _busy;
        public Parcel(DataObject what) => _in = what;
        public void SetAsyncMode(int on) => _on = on; public void GetAsyncMode(out int on) => on = _on;
        public void StartOperation(IntPtr none) => _busy = 1; public void InOperation(out int busy) => busy = _busy; public void EndOperation(int result, IntPtr none, int done) => _busy = 0;
        public void GetData(ref ComTypes.FORMATETC f, out ComTypes.STGMEDIUM m) => _in.GetData(ref f, out m);
        public void GetDataHere(ref ComTypes.FORMATETC f, ref ComTypes.STGMEDIUM m) => _in.GetDataHere(ref f, ref m);
        public int QueryGetData(ref ComTypes.FORMATETC f) => _in.QueryGetData(ref f);
        public int GetCanonicalFormatEtc(ref ComTypes.FORMATETC f, out ComTypes.FORMATETC same) => _in.GetCanonicalFormatEtc(ref f, out same);
        public void SetData(ref ComTypes.FORMATETC f, ref ComTypes.STGMEDIUM m, bool release) => _in.SetData(ref f, ref m, release);
        public ComTypes.IEnumFORMATETC EnumFormatEtc(ComTypes.DATADIR way) => _in.EnumFormatEtc(way);
        public int DAdvise(ref ComTypes.FORMATETC f, ComTypes.ADVF how, ComTypes.IAdviseSink to, out int id) => _in.DAdvise(ref f, how, to, out id);
        public void DUnadvise(int id) => _in.DUnadvise(id);
        public int EnumDAdvise(out ComTypes.IEnumSTATDATA? all) => _in.EnumDAdvise(out all);
    }
}
