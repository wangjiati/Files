// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// One node of the mind map tree: a listed item with its level, its parent and its load and expansion state.
	/// Nodes are created by <see cref="MindMapTree"/>.
	/// </summary>
	public sealed class MindMapNode
	{
		public MindMapNode(ListedItem item, int level, MindMapNode? parent)
		{
			Item = item;
			Level = level;
			Parent = parent;

			// Invisible until the tree has placed it
			Index = -1;
		}

		public ListedItem Item { get; }

		/// <summary>
		/// Depth counted from the root, which is level 1.
		/// </summary>
		public int Level { get; }

		public MindMapNode? Parent { get; }

		/// <summary>
		/// Null until the folder has been loaded.
		/// </summary>
		public IReadOnlyList<MindMapNode>? Children { get; internal set; }

		public bool IsLoaded { get; internal set; }
		public bool IsLoading { get; internal set; }
		public bool IsExpanded { get; internal set; }

		/// <summary>
		/// The folder shows all of its files regardless of the tree's file cap.
		/// </summary>
		public bool ShowAllFiles { get; internal set; }

		public int FolderCount { get; internal set; }
		public int FileCount { get; internal set; }

		/// <summary>
		/// How many files the tree's file cap withholds from the folder.
		/// </summary>
		public int HiddenFileCount { get; internal set; }

		/// <summary>
		/// Position in <see cref="MindMapTree.Visible"/>, or -1 while the node is not visible.
		/// </summary>
		public int Index { get; internal set; }

		public string Name => Item.ItemNameRaw ?? string.Empty;
		public string Path => Item.ItemPath ?? string.Empty;
		public bool IsFolder => Item.IsFolder;
		public bool IsVisible => Index >= 0;
		public bool CanExpand => IsFolder && Level < MindMapTree.MaxLevel;

		/// <summary>
		/// Whether the node offers to expand in place. An unloaded folder qualifies below the
		/// level limit; a loaded one needs withheld files or children it may still show.
		/// </summary>
		public bool IsExpandable
		{
			get
			{
				if (!IsFolder)
					return false;
				if (!IsLoaded)
					return Level < MindMapTree.MaxLevel;
				if (HiddenFileCount > 0 && !ShowAllFiles)
					return true;

				return Children is { Count: > 0 } && CanExpand;
			}
		}

		/// <summary>
		/// A folder that loading may enter on its own: not a shortcut and not a reparse point
		/// such as a junction or a symbolic link.
		/// </summary>
		public bool IsRealDirectory
			=> IsFolder && Item is not IShortcutItem && !Item.ItemFileAttributes.GetValueOrDefault().HasFlag(System.IO.FileAttributes.ReparsePoint);
	}
}
