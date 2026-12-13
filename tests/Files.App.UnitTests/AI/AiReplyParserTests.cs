// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiReplyParserTests
	{
		[TestMethod]
		public void TryParseBatchReply_IgnoresSurroundingText()
		{
			const string reply = "好的：\n[{\"i\":0,\"t\":\"文档\",\"s\":\"说明\"},{\"i\":1,\"t\":\"源码\",\"s\":\"\"}]\n以上。";

			Assert.IsTrue(AiReplyParser.TryParseBatchReply(reply, 2, out var items));

			Assert.AreEqual(2, items.Count);
			Assert.AreEqual("文档", items[0]!.Translation);
			Assert.AreEqual("说明", items[0]!.Summary);
			Assert.AreEqual("源码", items[1]!.Translation);
			Assert.AreEqual(string.Empty, items[1]!.Summary);
		}

		[TestMethod]
		public void TryParseBatchReply_MissingIndex_YieldsNull()
		{
			const string reply = "[{\"i\":0,\"t\":\"a\"},{\"i\":2,\"t\":\"c\"}]";

			Assert.IsTrue(AiReplyParser.TryParseBatchReply(reply, 3, out var items));

			Assert.AreEqual(3, items.Count);
			Assert.AreEqual("a", items[0]!.Translation);
			Assert.IsNull(items[1]);
			Assert.AreEqual("c", items[2]!.Translation);
		}

		[TestMethod]
		public void TryParseBatchReply_DuplicateIndex_KeepsFirst()
		{
			const string reply = "[{\"i\":0,\"t\":\"first\",\"s\":\"s1\"},{\"i\":0,\"t\":\"second\",\"s\":\"s2\"}]";

			Assert.IsTrue(AiReplyParser.TryParseBatchReply(reply, 2, out var items));

			Assert.AreEqual(2, items.Count);
			Assert.AreEqual("first", items[0]!.Translation);
			Assert.AreEqual("s1", items[0]!.Summary);
			Assert.IsNull(items[1]);
		}

		[TestMethod]
		public void TryParseBatchReply_NonStringValue_YieldsNullFields()
		{
			const string reply = "[{\"i\":0,\"t\":123,\"s\":true}]";

			Assert.IsTrue(AiReplyParser.TryParseBatchReply(reply, 1, out var items));

			Assert.AreEqual(1, items.Count);
			Assert.IsNotNull(items[0]);
			Assert.IsNull(items[0]!.Translation);
			Assert.IsNull(items[0]!.Summary);
		}

		[TestMethod]
		public void TryParseBatchReply_OutOfRangeIndex_IsIgnored()
		{
			const string reply = "[{\"i\":5,\"t\":\"x\"},{\"i\":-1,\"t\":\"y\"}]";

			Assert.IsTrue(AiReplyParser.TryParseBatchReply(reply, 2, out var items));

			Assert.AreEqual(2, items.Count);
			Assert.IsNull(items[0]);
			Assert.IsNull(items[1]);
		}

		[TestMethod]
		public void TryParseBatchReply_MissingSummary_IsNullSummaryOnly()
		{
			const string reply = "[{\"i\":0,\"t\":\"文档\"}]";

			Assert.IsTrue(AiReplyParser.TryParseBatchReply(reply, 1, out var items));

			Assert.AreEqual(1, items.Count);
			Assert.AreEqual("文档", items[0]!.Translation);
			Assert.IsNull(items[0]!.Summary);
		}

		[TestMethod]
		[DataRow("")]
		[DataRow("没有 JSON")]
		[DataRow("[{")]
		public void TryParseBatchReply_Invalid_ReturnsFalse(string reply)
		{
			Assert.IsFalse(AiReplyParser.TryParseBatchReply(reply, 2, out var items));

			Assert.AreEqual(0, items.Count);
		}

		[TestMethod]
		public void TryParseDelimited_ExactCount_ReturnsSegments()
		{
			Assert.IsTrue(AiReplyParser.TryParseDelimited("文档<SEP>设计书", 2, out var segments));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, segments.ToArray());
		}

		[TestMethod]
		public void TryParseDelimited_CountMismatch_ReturnsFalse()
		{
			Assert.IsFalse(AiReplyParser.TryParseDelimited("文档<SEP>设计书", 3, out var segments));

			Assert.AreEqual(0, segments.Count);

			Assert.IsFalse(AiReplyParser.TryParseDelimited("文档", 2, out var single));

			Assert.AreEqual(0, single.Count);
		}

		[TestMethod]
		public void TryParseDelimited_IgnoresSurroundingWhitespaceAndProse()
		{
			const string reply = "  好的：\n  文档 <SEP> 设计书  \n以上。  ";

			Assert.IsTrue(AiReplyParser.TryParseDelimited(reply, 2, out var segments));

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, segments.ToArray());
		}
	}
}
