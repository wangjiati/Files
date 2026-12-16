// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The direction keys that move through a mind map.
	/// </summary>
	public enum MindMapDirection
	{
		Up,
		Down,
		Left,
		Right,
		Home,
		End,
	}

	/// <summary>
	/// Where a direction key leads in a mind map: the nodes are stepped through in the order they
	/// are drawn, Right goes into a branch and Left back out of it.
	/// </summary>
	public static class MindMapNavigation
	{
		/// <summary>
		/// The node that should have the focus after the key. Null means the key should rather
		/// expand or collapse the current node in place, or that there is nowhere to go.
		/// </summary>
		public static MindMapNode? Move(MindMapTree tree, MindMapNode current, MindMapDirection direction)
		{
			switch (direction)
			{
				case MindMapDirection.Up:
					return Neighbor(tree, current.Index, -1);

				case MindMapDirection.Down:
					return Neighbor(tree, current.Index, 1);

				case MindMapDirection.Home:
					return tree.Visible[0];

				case MindMapDirection.End:
					return Neighbor(tree, tree.Visible.Count, -1);

				case MindMapDirection.Right:
					// A folder that offers its handle expands in place instead of moving on
					return current.IsFolder && !current.IsExpanded && current.IsExpandable
						? null
						: tree.GetShownChildren(current) is { Count: > 0 } children ? children[0] : null;

				case MindMapDirection.Left:
					// An expanded folder collapses in place, anything else goes back to its parent
					return current.IsFolder && current.IsExpanded ? null : current.Parent;

				default:
					return null;
			}
		}

		// The next node in the direction that can take the selection: the show-more row is not an item
		private static MindMapNode? Neighbor(MindMapTree tree, int index, int step)
		{
			for (var i = index + step; i >= 0 && i < tree.Visible.Count; i += step)
			{
				if (!tree.Visible[i].IsMoreFiles)
					return tree.Visible[i];
			}

			return null;
		}
	}
}
