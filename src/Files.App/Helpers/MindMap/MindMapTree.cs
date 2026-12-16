// Copyright (c) Files Community
// Licensed under the MIT License.

using Windows.Storage;

namespace Files.App.Helpers
{
	/// <summary>
	/// The mind map of one folder: which nodes are loaded and expanded, the order they are drawn
	/// in, the per-folder file cap, collapsing and search. Every method that changes what is drawn
	/// refreshes <see cref="Visible"/> before it returns.
	/// </summary>
	public sealed class MindMapTree
	{
		public const int MaxLevel = 16;
		public const int DefaultInitialDepth = 3;
		public const int MinFileCap = 1;
		public const int MaxFileCap = 100;
		public const int DefaultFileCap = 8;
		public const int MaxAutoLoadPerLevel = 200;

		// Keyed by reference: a row container only knows its own ListedItem
		private readonly Dictionary<ListedItem, MindMapNode> nodeByItem = new(ReferenceEqualityComparer.Instance);
		private readonly Dictionary<MindMapNode, MindMapNode> moreNodes = [];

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
		public int FileCap { get; private set; }

		/// <summary>
		/// Sets how many files a folder shows and redraws the tree for the new cap.
		/// </summary>
		public void SetFileCap(int fileCap)
		{
			if (fileCap == FileCap)
				return;

			FileCap = fileCap;
			Refresh();
		}

		/// <summary>
		/// Marks the folder as loading so that it is not requested a second time.
		/// </summary>
		public void BeginLoad(MindMapNode folder)
		{
			// A folder that starts loading is drawn where it was: nothing Visible is made of changes
			folder.IsLoading = true;
		}

		/// <summary>
		/// Attaches the children of a folder in the given order. The folder keeps its expansion state
		/// unless <paramref name="expand"/> asks for the expansion a freshly loaded folder gets.
		/// </summary>
		public void SetChildren(MindMapNode folder, IReadOnlyList<ListedItem> items, bool expand = false)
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

			if (expand)
				ExpandWithChildren(folder);

			Refresh();
		}

		/// <summary>
		/// Hangs the children of a loaded folder again from a fresh listing, in the given order. A
		/// child that is still there keeps its node, with what it has loaded and whether it is
		/// expanded, and takes the item of the listing. A child that is new gets a node and one that
		/// is gone is dropped. Returns whether the listing shows the children otherwise than the
		/// folder does now, by their paths, the spelling of a path included, or by their order.
		/// It shows them the same way or the folder is not loaded: nothing changes then. Loading a
		/// folder is the work of <see cref="SetChildren"/>.
		/// </summary>
		public bool RefreshChildren(MindMapNode folder, IReadOnlyList<ListedItem> items)
		{
			if (!folder.IsLoaded || ShowsListing(folder.Children, items))
				return false;

			var kept = new Dictionary<string, MindMapNode>(StringComparer.OrdinalIgnoreCase);

			if (folder.Children is { } children)
			{
				foreach (var child in children)
				{
					// The path is what a child is found by again
					if (!string.IsNullOrEmpty(child.Path))
						kept.TryAdd(child.Path, child);
				}
			}

			var refreshed = new List<MindMapNode>(items.Count);
			var folderCount = 0;

			foreach (var item in items)
			{
				// A child without a path cannot be found again, and neither can a path that changed from a file to a folder or back
				if (!string.IsNullOrEmpty(item.ItemPath) && kept.Remove(item.ItemPath, out var child) && child.IsFolder == item.IsFolder)
					child.Item = item;
				else
					child = new MindMapNode(item, folder.Level + 1, folder);

				refreshed.Add(child);

				if (item.IsFolder)
					folderCount++;
			}

			folder.Children = refreshed;
			folder.FolderCount = folderCount;
			folder.FileCount = refreshed.Count - folderCount;
			folder.IsLoaded = true;
			folder.IsLoading = false;

			Refresh();

			return true;
		}

		// Whether the folder shows just these children: each one under the very same path and of the same kind.
		// A child without a path cannot be found again, so such a listing never counts as the same one.
		private static bool ShowsListing(IReadOnlyList<MindMapNode>? children, IReadOnlyList<ListedItem> items)
			=> children is not null &&
				children.Count == items.Count &&
				children.Zip(items).All(pair =>
					!string.IsNullOrEmpty(pair.First.Path) &&
					string.Equals(pair.First.Path, pair.Second.ItemPath, StringComparison.Ordinal) &&
					pair.First.IsFolder == pair.Second.IsFolder);

		/// <summary>
		/// The children drawn below a node: none unless the node is an expanded loaded folder.
		/// Under the file cap every folder is kept plus the first <see cref="FileCap"/> files,
		/// followed by the row that shows the withheld files when clicked.
		/// </summary>
		public IReadOnlyList<MindMapNode> GetShownChildren(MindMapNode node)
		{
			if (!node.IsFolder || !node.IsLoaded || !node.IsExpanded || node.Children is not { Count: > 0 } children)
				return [];

			if (FileCap <= 0 || node.ShowAllFiles || node.FileCount <= FileCap)
				return children;

			var shown = new List<MindMapNode>(children.Count + 1);
			var fileCount = 0;

			foreach (var child in children)
			{
				if (!child.IsFolder && fileCount >= FileCap)
					continue;

				shown.Add(child);
				if (!child.IsFolder)
					fileCount++;
			}

			if (moreNodes.TryGetValue(node, out var more))
				shown.Add(more);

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
			var activeMore = new HashSet<MindMapNode>();

			foreach (var node in EnumerateAll())
			{
				node.Index = -1;
				node.HiddenFileCount = FileCap > 0 && !node.ShowAllFiles && node.FileCount > FileCap
					? node.FileCount - FileCap
					: 0;

				// An item that is listed twice resolves to its first node
				nodeByItem.TryAdd(node.Item, node);

				if (node.HiddenFileCount > 0)
				{
					if (!moreNodes.TryGetValue(node, out var more))
					{
						more = new MindMapNode(CreateMoreItem(), node.Level + 1, node, isMoreFiles: true);
						moreNodes[node] = more;
					}

					more.Index = -1;
					nodeByItem.TryAdd(more.Item, more);
					activeMore.Add(node);
				}
			}

			foreach (var folder in moreNodes.Keys.Where(folder => !activeMore.Contains(folder)).ToList())
			{
				moreNodes[folder].Index = -1;
				moreNodes.Remove(folder);
			}

			var visible = new List<MindMapNode>();
			AddVisible(Root, visible);
			Visible = visible;
		}

		private static ListedItem CreateMoreItem() => new(null)
		{
			ItemPath = string.Empty,
			ItemNameRaw = string.Empty,
			PrimaryItemAttribute = StorageItemTypes.File,
			ItemType = string.Empty,
		};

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
					// A folder at the level limit stays as it is: opening it would draw a level that is never asked for
					if (parent.IsExpanded || !parent.CanExpand)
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

		/// <summary>
		/// The loaded folder node at the path, the root included, or null when the tree holds none.
		/// Paths are compared without regard to case.
		/// </summary>
		public MindMapNode? FindFolder(string path)
		{
			if (string.IsNullOrEmpty(path))
				return null;

			foreach (var node in EnumerateAll())
			{
				if (node.IsLoaded && node.IsFolder && string.Equals(node.Path, path, StringComparison.OrdinalIgnoreCase))
					return node;
			}

			return null;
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
