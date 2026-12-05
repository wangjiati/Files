// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The mind map of one folder: which nodes are loaded and expanded, the order they are drawn
	/// in, the per-folder file cap, collapsing and search. Every method that changes state
	/// refreshes <see cref="Visible"/> before it returns.
	/// </summary>
	public sealed class MindMapTree
	{
		public const int MaxLevel = 16;
		public const int DefaultInitialDepth = 4;
		public const int DefaultFileCap = 8;
		public const int MaxAutoLoadPerLevel = 200;

		// Keyed by reference: a row container only knows its own ListedItem
		private readonly Dictionary<ListedItem, MindMapNode> nodeByItem = new(ReferenceEqualityComparer.Instance);

		public MindMapTree(ListedItem rootItem, int fileCap = DefaultFileCap)
		{
			Root = new MindMapNode(rootItem, 1, null) { IsExpanded = true };
			FileCap = fileCap;

			Refresh();
		}

		/// <summary>
		/// Expanded after construction. <see cref="CollapseAll"/> leaves the root expanded.
		/// </summary>
		public MindMapNode Root { get; }

		/// <summary>
		/// The nodes that are drawn: the root first, every parent followed by the children it shows.
		/// </summary>
		public IReadOnlyList<MindMapNode> Visible { get; private set; } = [];

		/// <summary>
		/// How many files a folder shows before the rest are withheld. Zero or less withholds nothing.
		/// </summary>
		public int FileCap { get; }

		/// <summary>
		/// Marks the folder as loading so that it is not requested a second time.
		/// </summary>
		public void BeginLoad(MindMapNode folder)
		{
			folder.IsLoading = true;

			Refresh();
		}

		/// <summary>
		/// Attaches the children of a folder in the given order. The folder keeps its expansion state.
		/// </summary>
		public void SetChildren(MindMapNode folder, IReadOnlyList<ListedItem> items)
		{
			var children = new List<MindMapNode>(items.Count);
			var folderCount = 0;

			foreach (var item in items)
			{
				children.Add(new MindMapNode(item, folder.Level + 1, folder));
				if (item.IsFolder)
					folderCount++;
			}

			folder.Children = children;
			folder.FolderCount = folderCount;
			folder.FileCount = children.Count - folderCount;
			folder.IsLoaded = true;
			folder.IsLoading = false;

			Refresh();
		}

		/// <summary>
		/// The children drawn below a node: none unless the node is an expanded loaded folder.
		/// Under the file cap every folder is kept plus the first <see cref="FileCap"/> files.
		/// </summary>
		public IReadOnlyList<MindMapNode> GetShownChildren(MindMapNode node)
		{
			if (!node.IsFolder || !node.IsLoaded || !node.IsExpanded || node.Children is not { Count: > 0 } children)
				return [];

			if (FileCap <= 0 || node.ShowAllFiles || node.FileCount <= FileCap)
				return children;

			var shown = new List<MindMapNode>(children.Count);
			var fileCount = 0;

			foreach (var child in children)
			{
				if (!child.IsFolder && fileCount >= FileCap)
					continue;

				shown.Add(child);
				if (!child.IsFolder)
					fileCount++;
			}

			return shown;
		}

		/// <summary>
		/// The visible folders of one level that loading should enumerate next: real directories
		/// below the level limit that are neither loaded nor loading, at most <see cref="MaxAutoLoadPerLevel"/>.
		/// </summary>
		public IReadOnlyList<MindMapNode> GetFoldersToLoad(int level)
		{
			var folders = new List<MindMapNode>();

			foreach (var node in Visible)
			{
				if (folders.Count == MaxAutoLoadPerLevel)
					break;

				if (node.Level == level && node.CanExpand && node.IsRealDirectory && !node.IsLoaded && !node.IsLoading)
					folders.Add(node);
			}

			return folders;
		}

		/// <summary>
		/// Recomputes <see cref="Visible"/>, the node indexes and the withheld file counts.
		/// Call it after changing node state directly.
		/// </summary>
		public void Refresh()
		{
			// Nodes below collapsed folders are not visible, but Find must still reach them
			nodeByItem.Clear();
			foreach (var node in EnumerateAll())
			{
				node.Index = -1;
				node.HiddenFileCount = FileCap > 0 && !node.ShowAllFiles && node.FileCount > FileCap
					? node.FileCount - FileCap
					: 0;

				// An item that is listed twice resolves to its first node
				nodeByItem.TryAdd(node.Item, node);
			}

			var visible = new List<MindMapNode>();
			AddVisible(Root, visible);
			Visible = visible;
		}

		/// <summary>
		/// Expands the loaded folders of one visible level the way a freshly loaded folder is expanded.
		/// </summary>
		public void ExpandLoadedFolders(int level)
		{
			foreach (var node in Visible)
			{
				if (node.Level == level && node.IsLoaded && node.IsFolder)
					ExpandWithChildren(node);
			}

			Refresh();
		}

		/// <summary>
		/// Expands the folder when it can still grow and has children to show.
		/// </summary>
		public void ExpandAfterLoad(MindMapNode folder)
		{
			ExpandWithChildren(folder);

			Refresh();
		}

		/// <summary>
		/// Collapses or expands a loaded node in place and returns whether it is expanded afterwards.
		/// </summary>
		public bool Toggle(MindMapNode node)
		{
			if (!node.CanExpand)
				return false;

			// Opening a folder that withholds files shows all of them
			if (node.HiddenFileCount > 0 && !node.IsExpanded)
				node.ShowAllFiles = true;

			node.IsExpanded = !node.IsExpanded && node.Children is { Count: > 0 };

			Refresh();

			return node.IsExpanded;
		}

		/// <summary>
		/// Lets the node show every file, regardless of <see cref="FileCap"/>.
		/// </summary>
		public void ShowAllFiles(MindMapNode node)
		{
			node.ShowAllFiles = true;

			Refresh();
		}

		/// <summary>
		/// Collapses every folder below the root and returns every folder to its file cap.
		/// Loaded folders stay loaded.
		/// </summary>
		public void CollapseAll()
		{
			foreach (var node in EnumerateAll())
			{
				node.ShowAllFiles = false;
				if (node != Root)
					node.IsExpanded = false;
			}

			Refresh();
		}

		/// <summary>
		/// Collapses every folder at <paramref name="depth"/> or deeper, the root included, and
		/// returns whether anything changed.
		/// </summary>
		public bool CollapseDeeperThan(int depth)
		{
			var changed = false;

			foreach (var node in EnumerateAll())
			{
				if (node.Level < depth || !node.IsExpanded)
					continue;

				node.IsExpanded = false;
				changed = true;
			}

			Refresh();

			return changed;
		}

		/// <summary>
		/// Every loaded node, collapsed or not, whose name contains the trimmed query regardless of
		/// case, in pre-order.
		/// </summary>
		public IReadOnlyList<MindMapNode> FindAll(string? query)
		{
			if (string.IsNullOrWhiteSpace(query))
				return [];

			var value = query.Trim();
			var matches = new List<MindMapNode>();

			foreach (var node in EnumerateAll())
			{
				if (node.Name.Contains(value, StringComparison.OrdinalIgnoreCase))
					matches.Add(node);
			}

			return matches;
		}

		/// <summary>
		/// Makes the given nodes visible: expands their collapsed ancestors and lifts the file cap
		/// that withholds a node. Returns whether anything changed.
		/// </summary>
		public bool Reveal(IEnumerable<MindMapNode> nodes)
		{
			var changed = false;

			foreach (var node in nodes)
			{
				// Walk up to the root: an ancestor of an expanded folder may still be collapsed
				for (var parent = node.Parent; parent is not null; parent = parent.Parent)
				{
					if (parent.IsExpanded)
						continue;

					parent.IsExpanded = true;
					changed = true;
				}

				// A file beyond its own folder's cap stays hidden however many folders are expanded
				var withholding = FindWithholdingFolder(node);
				if (withholding is not null)
				{
					withholding.ShowAllFiles = true;
					changed = true;
				}
			}

			Refresh();

			return changed;
		}

		/// <summary>
		/// The index of the node's top-level branch among the root's children. The root is branch 0.
		/// </summary>
		public int GetBranchIndex(MindMapNode node)
		{
			if (node == Root)
				return 0;

			while (node.Parent is { } parent && parent != Root)
				node = parent;

			var branches = Root.Children;
			if (branches is null)
				return 0;

			for (var i = 0; i < branches.Count; i++)
			{
				if (branches[i] == node)
					return i;
			}

			return 0;
		}

		/// <summary>
		/// The node that holds this exact item, or null when the item is not loaded into the tree.
		/// </summary>
		public MindMapNode? Find(ListedItem item)
		{
			return item is not null && nodeByItem.TryGetValue(item, out var node)
				? node
				: null;
		}

		private static void ExpandWithChildren(MindMapNode folder)
			=> folder.IsExpanded = folder.CanExpand && folder.Children is { Count: > 0 };

		// The folder whose file cap withholds the node, or null when nothing does
		private MindMapNode? FindWithholdingFolder(MindMapNode node)
		{
			var folder = node.Parent;

			if (folder is null || node.IsFolder || FileCap <= 0 || !folder.IsLoaded || folder.ShowAllFiles)
				return null;

			if (folder.Children is not { } children)
				return null;

			var filesBefore = 0;
			foreach (var child in children)
			{
				if (child == node)
					return filesBefore >= FileCap ? folder : null;
				if (!child.IsFolder)
					filesBefore++;
			}

			return null;
		}

		private void AddVisible(MindMapNode node, List<MindMapNode> visible)
		{
			node.Index = visible.Count;
			visible.Add(node);

			foreach (var child in GetShownChildren(node))
				AddVisible(child, visible);
		}

		// Every node in pre-order, the ones below collapsed folders included
		private IEnumerable<MindMapNode> EnumerateAll()
		{
			var pending = new Stack<MindMapNode>();
			pending.Push(Root);

			while (pending.Count > 0)
			{
				var node = pending.Pop();
				yield return node;

				if (node.Children is not { } children)
					continue;

				for (var i = children.Count - 1; i >= 0; i--)
					pending.Push(children[i]);
			}
		}
	}
}
