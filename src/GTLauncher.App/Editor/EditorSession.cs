using System;
using System.Collections.Generic;
using System.Linq;
using GTLauncher.Core.Layout;

namespace GTLauncher.UI.Editor
{
    /// <summary>편집 한 번의 상태. 저장하기 전까지 원래 문서는 바뀌지 않는다.</summary>
    public sealed class EditorSession
    {
        // 다시 편집을 시작해도 붙여 넣을 수 있게 유지한다.
        private static IReadOnlyList<Tile> _clipboard = new Tile[0];

        private readonly UndoHistory _history;
        private readonly List<Guid> _selection = new List<Guid>();
        private LayoutDocument _preview;

        public EditorSession(LayoutDocument document, Guid pageId)
        {
            _history = new UndoHistory(document);
            PageId = pageId;
        }

        public LayoutDocument Document => _preview ?? _history.Current;
        public Guid PageId { get; private set; }
        public Page Page => Document.FindPage(PageId) ?? Document.Home;

        /// <summary>선택한 타일. 마지막에 선택한 것이 기준 타일이다.</summary>
        public IReadOnlyList<Guid> Selection => _selection;
        public IReadOnlyList<Tile> SelectedTiles => Page.Tiles.Where(t => _selection.Contains(t.Id)).ToList();
        public Tile Primary => _selection.Count == 0 ? null : Page.Tiles.FirstOrDefault(t => t.Id == _selection[_selection.Count - 1]);

        public bool IsChanged => !ReferenceEquals(_history.Current, _history.Original);
        public bool CanUndo => _history.CanUndo;
        public bool CanRedo => _history.CanRedo;
        public bool CanPaste => _clipboard.Count > 0;

        public event Action Changed;

        /// <summary>편집 항목 입력란으로 초점을 옮겨 달라는 요청</summary>
        public event Action PropertiesRequested;
        public event Action SaveRequested;

        public void Apply(LayoutDocument document, string mergeKey = null)
        {
            _preview = null;
            _history.Push(document, mergeKey);
            Refresh();
        }

        /// <summary>끄는 동안의 모습. 기록에는 남기지 않는다.</summary>
        public void Preview(LayoutDocument document)
        {
            _preview = document;
            Changed?.Invoke();
        }

        public void CommitPreview()
        {
            if (_preview != null) Apply(_preview);
        }

        public void CancelPreview()
        {
            _preview = null;
            Changed?.Invoke();
        }

        public void ChangeSelected(Func<Tile, Tile> change, string mergeKey = null)
        {
            if (_selection.Count == 0) return;
            string key = mergeKey == null ? null : mergeKey + string.Join(",", _selection);
            Apply(Document.UpdateTiles(PageId, _selection, change), key);
        }

        public void Select(IEnumerable<Guid> ids)
        {
            var wanted = ids.ToList();
            _selection.Clear();
            _selection.AddRange(wanted);
            Refresh();
        }

        public void ToggleSelected(Guid id)
        {
            if (!_selection.Remove(id)) _selection.Add(id);
            Refresh();
        }

        public void ShowPage(Guid pageId)
        {
            if (pageId == PageId) return;
            PageId = pageId;
            _selection.Clear();
            Refresh();
        }

        public void RequestProperties() => PropertiesRequested?.Invoke();

        public void RequestSave() => SaveRequested?.Invoke();

        public void Undo() => Step(_history.Undo);
        public void Redo() => Step(_history.Redo);

        private void Step(Func<bool> move)
        {
            _preview = null;
            var before = Document;
            if (!move()) return;
            // 보고 있지 않은 페이지가 바뀌면 그 페이지로 옮겨 무엇이 바뀌었는지 보이게 한다.
            if (ReferenceEquals(before.FindPage(PageId), Document.FindPage(PageId)))
            {
                var changed = Document.Pages.FirstOrDefault(p => !ReferenceEquals(before.FindPage(p.Id), p));
                if (changed != null) PageId = changed.Id;
            }
            Refresh();
        }

        public void Copy()
        {
            if (_selection.Count > 0) _clipboard = SelectedTiles;
        }

        public void Cut()
        {
            Copy();
            Delete();
        }

        public void Paste() => Paste(_clipboard);

        public void Duplicate() => Paste(SelectedTiles);

        public void Delete()
        {
            if (_selection.Count > 0) Apply(Document.RemoveTiles(PageId, _selection));
        }

        public Tile AddTile(int x, int y)
        {
            var tile = new Tile { Id = Guid.NewGuid(), Label = Text.Get("NewTile"), Bounds = LayoutEdits.FindFreeSpot(Page, Document.Canvas, 80, 70, x, y) };
            Apply(Document.AddTiles(PageId, new[] { tile }));
            Select(new[] { tile.Id });
            return tile;
        }

        private void Paste(IReadOnlyList<Tile> tiles)
        {
            if (tiles.Count == 0) return;
            var document = Document.Paste(PageId, tiles, out var ids);
            Apply(document);
            Select(ids);
        }

        private void Refresh()
        {
            if (Document.FindPage(PageId) == null) PageId = Document.HomePageId;
            var existing = new HashSet<Guid>(Page.Tiles.Select(t => t.Id));
            _selection.RemoveAll(id => !existing.Contains(id));
            Changed?.Invoke();
        }
    }
}
