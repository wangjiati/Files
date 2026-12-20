// Copyright (c) Files Community
// Licensed under the MIT License.

using Windows.Storage;

namespace Files.App.Helpers
{
	/// <summary>
	/// The mind map of one folder: which nodes are loaded and expanded, the order they are drawn
	/// in, the per-folder file and folder caps, collapsing and search. Every method that changes
	/// what is drawn refreshes <see cref="Visible"/> before it returns.
	/// </summary>
	public sealed class MindMapTree
	{
		public const int MaxLevel = 16;
		public const int DefaultInitialDepth = 3;
		public const int MinFileCap = 1;
		public const int MaxFileCap = 100;
		public const int DefaultFileCap = 8;
		public const int MinFolderCap = 1;
		public const int MaxFolderCap = 100;
		public const int DefaultFolderCap = 8;
		public const int MaxAutoLoadPerLevel = 200;

		// Keyed by reference: a row container only knows its own ListedItem
		private readonly Dictionary<ListedItem, MindMapNode> nodeByItem = new(ReferenceEqualityComparer.Instance);
		private readonly Dictionary<MindMapNode, MindMapNode> moreFileNodes = [];
		private readonly Dictionary<MindMapNode, MindMapNode> moreFolderNodes = [];

		public MindMapTree(ListedItem rootItem, int fileCap = DefaultFileCap, int folderCap = DefaultFolderCap)
		{
			Root = new MindMapNode(rootItem, 1, null) { IsExpanded = true };
			FileCap = fileCap;
			FolderCap = folderCap;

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
		/// How many subfolders a folder shows before the rest are withheld. Zero or less withholds nothing.
		/// </summary>
		public int FolderCap { get; private set; }

		/// <summary>
		/// Sets how many subfolders a folder shows and redraws the tree for the new cap.
		/// </summary>
		public void SetFolderCap(int folderCap)
		{
			if (folderCap == FolderCap)
				return;

			FolderCap = folderCap;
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
		/// Where it shows them the same way nothing changes, but that the nodes take the items of the
		/// listing where <paramref name="takeItems"/> asks for it, which leaves what they loaded and
		/// whether they are open as it is. A folder that is not loaded is left to the load, which is
		/// the work of <see cref="SetChildren"/>.
		/// </summary>
		public bool RefreshChildren(MindMapNode folder, IReadOnlyList<ListedItem> items, bool takeItems = false)
		{
			if (!folder.IsLoaded || folder.Children is not { } current)
				return false;

			if (ShowsListing(current, items))
			{
				// The rows still show the items the nodes hold, which the nodes keep unless asked to take the new ones
				if (!takeItems)
					return false;

				foreach (var (child, item) in current.Zip(items))
					child.Item = item;

				Refresh();

				return false;
			}

			var kept = new Dictionary<string, MindMapNode>(StringComparer.OrdinalIgnoreCase);

			foreach (var child in current)
			{
				// The path is what a child is found by again
				if (!string.IsNullOrEmpty(child.Path))
					kept.TryAdd(child.Path, child);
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
		/// Under the caps a folder shows its first <see cref="FileCap"/> files and first
		/// <see cref="FolderCap"/> subfolders, followed by the rows that show the withheld ones when clicked.
		/// </summary>
		public IReadOnlyList<MindMapNode> GetShownChildren(MindMapNode node)
		{
			if (!node.IsFolder || !node.IsLoaded || !node.IsExpanded || node.Children is not { Count: > 0 } children)
				return [];

			var limitFiles = FileCap > 0 && !node.ShowAllFiles && node.FileCount > FileCap;
			var limitFolders = FolderCap > 0 && !node.ShowAllFolders && node.FolderCount > FolderCap;

			if (!limitFiles && !limitFolders)
				return children;

			var shown = new List<MindMapNode>(children.Count + 2);
			var fileCount = 0;
			var folderCount = 0;

			foreach (var child in children)
			{
				if (child.IsFolder)
				{
					if (limitFolders && folderCount >= FolderCap)
						continue;

					folderCount++;
				}
				else
				{
					if (limitFiles && fileCount >= FileCap)
						continue;

					fileCount++;
				}

				shown.Add(child);
			}

			if (limitFolders && moreFolderNodes.TryGetValue(node, out var moreFolders))
				shown.Add(moreFolders);

			if (limitFiles && moreFileNodes.TryGetValue(node, out var moreFiles))
				shown.Add(moreFiles);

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
		/// Recomputes <see cref="Visible"/>, the node indexes and the withheld file and folder counts.
		/// Call it after changing node state directly.
		/// </summary>
		public void Refresh()
		{
			// Nodes below collapsed folders are not visible, but Find must still reach them
			nodeByItem.Clear();
			var activeFileMore = new HashSet<MindMapNode>();
			var activeFolderMore = new HashSet<MindMapNode>();

			foreach (var node in EnumerateAll())
			{
				node.Index = -1;
				node.HiddenFileCount = FileCap > 0 && !node.ShowAllFiles && node.FileCount > FileCap
					? node.FileCount - FileCap
					: 0;
				node.HiddenFolderCount = FolderCap > 0 && !node.ShowAllFolders && node.FolderCount > FolderCap
					? node.FolderCount - FolderCap
					: 0;

				// An item that is listed twice resolves to its first node
				nodeByItem.TryAdd(node.Item, node);

				if (node.HiddenFileCount > 0)
				{
					if (!moreFileNodes.TryGetValue(node, out var more))
					{
						more = new MindMapNode(CreateMoreItem(), node.Level + 1, node, isMoreFiles: true);
						moreFileNodes[node] = more;
					}

					more.Index = -1;
					nodeByItem.TryAdd(more.Item, more);
					activeFileMore.Add(node);
				}

				if (node.HiddenFolderCount > 0)
				{
					if (!moreFolderNodes.TryGetValue(node, out var more))
					{
						more = new MindMapNode(CreateMoreItem(), node.Level + 1, node, isMoreFolders: true);
						moreFolderNodes[node] = more;
					}

					more.Index = -1;
					nodeByItem.TryAdd(more.Item, more);
					activeFolderMore.Add(node);
				}
			}

			foreach (var folder in moreFileNodes.Keys.Where(folder => !activeFileMore.Contains(folder)).ToList())
			{
				moreFileNodes[folder].Index = -1;
				moreFileNodes.Remove(folder);
			}

			foreach (var folder in moreFolderNodes.Keys.Where(folder => !activeFolderMore.Contains(folder)).ToList())
			{
				moreFolderNodes[folder].Index = -1;
				moreFolderNodes.Remove(folder);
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
		/// Lets the node show every subfolder, regardless of <see cref="FolderCap"/>.
		/// </summary>
		public void ShowAllFolders(MindMapNode node)
		{
			node.ShowAllFolders = true;

			Refresh();
		}

		/// <summary>
		/// The first subfolder or file that the show-more row of <paramref name="folder"/> withholds:
		/// the one after <see cref="FolderCap"/> or <see cref="FileCap"/> in the order of the
		/// folder's children. Null when the folder holds no such child.
		/// </summary>
		public MindMapNode? FirstNewlyShownChild(MindMapNode folder, bool folders)
			=> folder.Children is { } children
				? children.Where(node => node.IsFolder == folders).ElementAtOrDefault(folders ? FolderCap : FileCap)
				: null;

		/// <summary>
		/// Collapses every folder below the root and returns every folder to its file and folder caps.
		/// Loaded folders stay loaded.
		/// </summary>
		public void CollapseAll()
		{
			foreach (var node in EnumerateAll())
			{
				node.ShowAllFiles = false;
				node.ShowAllFolders = false;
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
		/// case, or that <paramref name="extraMatch"/> takes, in pre-order.
		/// </summary>
		public IReadOnlyList<MindMapNode> FindAll(string? query, Func<MindMapNode, bool>? extraMatch = null)
		{
			if (string.IsNullOrWhiteSpace(query))
				return [];

			var value = query.Trim();
			var matches = new List<MindMapNode>();

			foreach (var node in EnumerateAll())
			{
				if (node.Name.Contains(value, StringComparison.OrdinalIgnoreCase) || extraMatch?.Invoke(node) == true)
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

				// An item beyond its own folder's cap stays hidden however many folders are expanded
				var withholding = FindWithholdingFolder(node);
				if (withholding is { } cap)
				{
					if (cap.Folders)
						cap.Folder.ShowAllFolders = true;
					else
						cap.Folder.ShowAllFiles = true;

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

		// The folder whose file or folder cap withholds the node, and which cap, or null when nothing does
		private (MindMapNode Folder, bool Folders)? FindWithholdingFolder(MindMapNode node)
		{
			var folder = node.Parent;

			if (folder is null || !folder.IsLoaded)
				return null;

			var cap = node.IsFolder ? FolderCap : FileCap;
			if (cap <= 0 || (node.IsFolder ? folder.ShowAllFolders : folder.ShowAllFiles))
				return null;

			if (folder.Children is not { } children)
				return null;

			var itemsBefore = 0;
			foreach (var child in children)
			{
				if (child == node)
					return itemsBefore >= cap ? (folder, node.IsFolder) : null;
				if (child.IsFolder == node.IsFolder)
					itemsBefore++;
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
