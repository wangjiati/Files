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
					return current.Index > 0 ? tree.Visible[current.Index - 1] : null;

				case MindMapDirection.Down:
					return current.Index >= 0 && current.Index < tree.Visible.Count - 1
						? tree.Visible[current.Index + 1]
						: null;

				case MindMapDirection.Home:
					return tree.Visible[0];

				case MindMapDirection.End:
					return tree.Visible[^1];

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
	}
}
