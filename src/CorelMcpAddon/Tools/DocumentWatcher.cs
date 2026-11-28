using System;
using CorelMcp.Json;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Tools
{
    /// <summary>
    /// Subscribes to the active CorelDRAW document's own events so that an edit made by the user
    /// between two MCP calls (a colour, a font, a move) invalidates the preview cache and is
    /// reported by the next <c>preview</c>. The handlers run on CorelDRAW's UI thread and only
    /// touch <see cref="PreviewCache"/>: no COM access, no rendering, no logging per event.
    /// </summary>
    public static class DocumentWatcher
    {
        private static readonly object Gate = new object();
        private static Watcher _watcher;

        /// <summary>
        /// Attach to <paramref name="doc"/>'s events, replacing a watcher on another document.
        /// Must run on CorelDRAW's UI thread; <c>preview</c> calls it before looking at the cache.
        /// </summary>
        public static void EnsureAttached(corel.Document doc)
        {
            if (doc == null) return;

            var key = DocumentKey(doc);
            lock (Gate)
            {
                if (_watcher != null && _watcher.IsAttached &&
                    string.Equals(_watcher.Key, key, StringComparison.Ordinal))
                    return;

                if (_watcher != null)
                {
                    _watcher.Detach();
                    _watcher = null;
                }

                var source = doc as corel.DIVGDocumentEvents_Event;
                if (source == null)
                {
                    Log.Warn("preview: the active document does not expose CorelDRAW document events; " +
                             "manual edits are detected by the shape signature only.");
                    return;
                }

                var watcher = new Watcher(source, key);
                if (watcher.Attach())
                {
                    _watcher = watcher;
                    Log.Info("preview: watching document edits on '" + key + "'.");
                }
            }
        }

        private static string DocumentKey(corel.Document doc)
        {
            var name = CorelJson.Safe(() => doc.Name) ?? string.Empty;
            var file = CorelJson.Safe(() => doc.FileName) ?? string.Empty;
            return name + "|" + file;
        }

        /// <summary>
        /// One subscription. It owns its handlers, so a <c>Close</c> from an old document can only
        /// detach that document's source, never the watcher of the document that replaced it.
        /// </summary>
        private sealed class Watcher
        {
            private readonly corel.DIVGDocumentEvents_Event _source;
            private bool _attached;

            public readonly string Key;

            public Watcher(corel.DIVGDocumentEvents_Event source, string key)
            {
                _source = source;
                Key = key;
            }

            public bool IsAttached
            {
                get { return _attached; }
            }

            public bool Attach()
            {
                // Mark attached before subscribing: if one of the += calls throws, Detach must
                // still try to remove the handlers that did get added.
                _attached = true;
                try
                {
                    _source.ShapeChange += OnShapeChange;
                    _source.ShapeMove += OnShapeMove;
                    _source.ShapeTransform += OnShapeTransform;
                    _source.ShapeCreate += OnShapeCreate;
                    _source.ShapeDelete += OnShapeDelete;
                    _source.LayerChange += OnLayerChange;
                    _source.LayerCreate += OnLayerCreate;
                    _source.LayerDelete += OnLayerDelete;
                    _source.PageChange += OnPageChange;
                    _source.PageCreate += OnPageCreate;
                    _source.PageDelete += OnPageDelete;
                    _source.Close += OnClose;
                    _attached = true;
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Warn("preview: could not subscribe to CorelDRAW document events: " + ex.Message);
                    Detach();
                    return false;
                }
            }

            public void Detach()
            {
                if (!_attached) return;
                _attached = false;

                try
                {
                    _source.ShapeChange -= OnShapeChange;
                    _source.ShapeMove -= OnShapeMove;
                    _source.ShapeTransform -= OnShapeTransform;
                    _source.ShapeCreate -= OnShapeCreate;
                    _source.ShapeDelete -= OnShapeDelete;
                    _source.LayerChange -= OnLayerChange;
                    _source.LayerCreate -= OnLayerCreate;
                    _source.LayerDelete -= OnLayerDelete;
                    _source.PageChange -= OnPageChange;
                    _source.PageCreate -= OnPageCreate;
                    _source.PageDelete -= OnPageDelete;
                    _source.Close -= OnClose;
                }
                catch (Exception ex)
                {
                    Log.Warn("preview: could not unsubscribe from CorelDRAW document events: " + ex.Message);
                }
            }

            private void Mark()
            {
                try
                {
                    PreviewCache.MarkDocumentChanged(!PreviewCache.IsMcpCallActive);
                }
                catch
                {
                    // A document event must never take CorelDRAW down.
                }
            }

            private void OnShapeChange(corel.Shape shape, corel.cdrShapeChangeScope scope) { Mark(); }
            private void OnShapeMove(corel.Shape shape) { Mark(); }
            private void OnShapeTransform(corel.Shape shape) { Mark(); }
            private void OnShapeCreate(corel.Shape shape) { Mark(); }
            private void OnShapeDelete(int count) { Mark(); }
            private void OnLayerChange(corel.Layer layer) { Mark(); }
            private void OnLayerCreate(corel.Layer layer) { Mark(); }
            private void OnLayerDelete(int count) { Mark(); }
            private void OnPageChange(corel.Page page) { Mark(); }
            private void OnPageCreate(corel.Page page) { Mark(); }
            private void OnPageDelete(int count) { Mark(); }

            private void OnClose()
            {
                Detach();
            }
        }
    }
}
