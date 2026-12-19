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
	/// are drawn, and Left and Right go into a branch and back out of it the way the map grows.
	/// </summary>
	public static class MindMapNavigation
	{
		/// <summary>
		/// The node that should have the focus after the key. Null means the key should rather
		/// expand or collapse the current node in place, or that there is nowhere to go.
		/// Left and Right follow <paramref name="growth"/>: the key that points the way the map grows
		/// goes into a branch. One that grows both ways goes by <paramref name="leftBranches"/>, the
		/// side of every child the root shows, true for the left.
		/// </summary>
		public static MindMapNode? Move(MindMapTree tree, MindMapNode current, MindMapDirection direction, MindMapGrowthDirection growth = MindMapGrowthDirection.Right, IReadOnlyList<bool>? leftBranches = null)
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

				case MindMapDirection.Right or MindMapDirection.Left:
					return StepSideways(tree, current, direction, growth, leftBranches);

				default:
					return null;
			}
		}

		/// <summary>
		/// Whether Left or Right points at the children of the node. In a map that grows to the
		/// right the right key does and the left key is the way back; in one that grows to the left
		/// it is the other way round. One that grows both ways goes by the side of the branch of the
		/// root the node hangs below, and on the root each key points at the first child on its side,
		/// which is no way in while that side shows no child. <paramref name="leftBranches"/> that are
		/// missing or do not match the children the root shows count as all on the right.
		/// The other keys point neither way.
		/// </summary>
		public static bool GoesIntoBranch(MindMapTree tree, MindMapNode current, MindMapDirection key, MindMapGrowthDirection growth, IReadOnlyList<bool>? leftBranches)
		{
			if (key is not (MindMapDirection.Left or MindMapDirection.Right))
				return false;

			if (growth == MindMapGrowthDirection.Left)
				return key == MindMapDirection.Left;

			if (growth == MindMapGrowthDirection.Both && current == tree.Root)
				return FirstChildToward(tree, key, leftBranches) is not null;

			// A map that grows both ways enters from the side of the node's branch; any other grows to the right
			var entersFromTheLeft = growth == MindMapGrowthDirection.Both && IsBranchOnTheLeft(tree, current, leftBranches);

			return key == (entersFromTheLeft ? MindMapDirection.Left : MindMapDirection.Right);
		}

		// Where Left or Right leads: into the children of the node, or back out to its parent
		private static MindMapNode? StepSideways(MindMapTree tree, MindMapNode current, MindMapDirection key, MindMapGrowthDirection growth, IReadOnlyList<bool>? leftBranches)
		{
			if (!GoesIntoBranch(tree, current, key, growth, leftBranches))
			{
				// An expanded folder collapses in place, anything else goes back to its parent
				return current.IsFolder && current.IsExpanded ? null : current.Parent;
			}

			// A folder that offers its handle expands in place instead of moving on
			if (current.IsFolder && !current.IsExpanded && current.IsExpandable)
				return null;

			// The root of a map that grows both ways enters toward the first child on the side of the key
			if (growth == MindMapGrowthDirection.Both && current == tree.Root)
				return FirstChildToward(tree, key, leftBranches);

			// A file, an empty folder and a show-more row have no child to go to
			return tree.GetShownChildren(current) is { Count: > 0 } children ? children[0] : null;
		}

		// The next node in the direction, in the order the map is drawn, or null at the end of it
		private static MindMapNode? Neighbor(MindMapTree tree, int index, int step)
		{
			var next = index + step;

			return next >= 0 && next < tree.Visible.Count ? tree.Visible[next] : null;
		}

		// The first child the root shows on the side the key points at, or null while it shows none
		private static MindMapNode? FirstChildToward(MindMapTree tree, MindMapDirection key, IReadOnlyList<bool>? leftBranches)
		{
			var shown = tree.GetShownChildren(tree.Root);
			var left = key == MindMapDirection.Left;

			for (var i = 0; i < shown.Count; i++)
			{
				if (IsOnTheLeft(shown, i, leftBranches) == left)
					return shown[i];
			}

			return null;
		}

		// Whether the child the root shows at the index is on the left. Sides that are missing or do
		// not match the children the root shows count as all on the right.
		private static bool IsOnTheLeft(IReadOnlyList<MindMapNode> shown, int index, IReadOnlyList<bool>? leftBranches)
			=> leftBranches is not null && leftBranches.Count == shown.Count && leftBranches[index];

		// Whether the branch of the root that the node hangs below is on the left: a child the root
		// shows is its own branch, a show-more row of the root included
		private static bool IsBranchOnTheLeft(MindMapTree tree, MindMapNode node, IReadOnlyList<bool>? leftBranches)
		{
			var shown = tree.GetShownChildren(tree.Root);

			// Sides that are missing or do not match the children the root shows count as all on the right
			if (leftBranches is null || leftBranches.Count != shown.Count)
				return false;

			var branch = node;
			while (branch.Parent is { } parent && parent != tree.Root)
				branch = parent;

			for (var i = 0; i < shown.Count; i++)
			{
				if (ReferenceEquals(shown[i], branch))
					return leftBranches[i];
			}

			return false;
		}
	}
}
