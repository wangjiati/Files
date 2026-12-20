// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	/// <summary>
	/// The side of every branch of a mind map that grows both ways. The children of the root are
	/// split into a right and a left half by the rows they take up, and keep their side until the
	/// root holds other children: expanding, collapsing, the caps and search never move a branch.
	/// The one time they are split again is when the levels a session starts with are in.
	/// </summary>
	public sealed class MindMapBranchSides
	{
		// Keyed by reference: a child that a new listing keeps is the same node
		private readonly Dictionary<MindMapNode, bool> leftByBranch = [];
		private MindMapNode[] branches = [];

		/// <summary>
		/// The side of every child the root shows, in the order of
		/// <see cref="MindMapTree.GetShownChildren(MindMapNode)"/> for the root: true for the left.
		/// The sides are split again when the root does not hold the same children in the same order
		/// any more, and by <see cref="Rebalance"/>. A show-more row takes the side of the real child
		/// shown before it, the right when there is none.
		/// </summary>
		public IReadOnlyList<bool> Of(MindMapTree tree)
		{
			var children = tree.Root.Children;
			if (!AreTheSplitBranches(children))
				Split(tree, children);

			var shown = tree.GetShownChildren(tree.Root);
			var sides = new bool[shown.Count];
			var last = false;

			for (var i = 0; i < shown.Count; i++)
			{
				if (!shown[i].IsMore)
					last = leftByBranch.GetValueOrDefault(shown[i]);

				sides[i] = last;
			}

			return sides;
		}

		/// <summary>
		/// Whether the branch of the root that the node hangs below is on the left. The root and a
		/// node below none of the children the sides were split for are on the right.
		/// </summary>
		public bool IsLeft(MindMapNode node)
		{
			for (MindMapNode? current = node; current is not null; current = current.Parent)
			{
				if (leftByBranch.TryGetValue(current, out var left))
					return left;
			}

			return false;
		}

		/// <summary>
		/// Splits the branches of the root again by the rows they take up now. A session lists the root
		/// before any level below it is loaded, so every branch weighs one row when the sides are first
		/// split; the page calls this once, when the levels the session starts with are in.
		/// </summary>
		public void Rebalance(MindMapTree tree)
			=> Split(tree, tree.Root.Children);

		// Whether the children of the root are the nodes the sides were split for, one by one in the same order
		private bool AreTheSplitBranches(IReadOnlyList<MindMapNode>? children)
		{
			if (children is null)
				return branches.Length == 0;

			if (children.Count != branches.Length)
				return false;

			for (var i = 0; i < branches.Length; i++)
			{
				if (!ReferenceEquals(branches[i], children[i]))
					return false;
			}

			return true;
		}

		// Splits the children of the root into a right and a left half by the rows each one takes up
		// now: the first k of them go right and the others left, k being the split whose two sides
		// differ least in their rows
		private void Split(MindMapTree tree, IReadOnlyList<MindMapNode>? children)
		{
			branches = children?.ToArray() ?? [];
			leftByBranch.Clear();

			var shown = new HashSet<MindMapNode>(tree.GetShownChildren(tree.Root));
			var weights = new int[branches.Length];
			var total = 0;

			for (var i = 0; i < branches.Length; i++)
			{
				// A branch that the caps of the root withhold counts as one row, the least it can take
				weights[i] = shown.Contains(branches[i]) ? Rows(tree, branches[i]) : 1;
				total += weights[i];
			}

			var split = 0;
			var smallest = int.MaxValue;
			var rightRows = 0;

			for (var k = 0; k <= weights.Length; k++)
			{
				var difference = Math.Abs(2 * rightRows - total);

				// Alike differences take the larger k, which keeps a lone branch on the right
				if (difference <= smallest)
				{
					smallest = difference;
					split = k;
				}

				if (k < weights.Length)
					rightRows += weights[k];
			}

			for (var i = 0; i < branches.Length; i++)
				leftByBranch[branches[i]] = i >= split;
		}

		// The rows a node takes up: one, or the rows of the children it shows added up
		private static int Rows(MindMapTree tree, MindMapNode node)
		{
			var children = tree.GetShownChildren(node);
			if (children.Count == 0)
				return 1;

			var rows = 0;
			foreach (var child in children)
				rows += Rows(tree, child);

			return rows;
		}
	}
}
