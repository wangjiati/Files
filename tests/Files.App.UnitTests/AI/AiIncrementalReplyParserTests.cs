// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.AI;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace Files.App.UnitTests.AI
{
	[TestClass]
	public class AiIncrementalReplyParserTests
	{
		[TestMethod]
		public void Delimited_EmitsSegmentWhenSeparatorCompletes()
		{
			var parser = AiIncrementalReplyParser.CreateDelimited(expectedCount: 2);

			Assert.AreEqual(0, parser.Feed("文档<SE").Count);

			CollectionAssert.AreEqual(new[] { "文档" }, Texts(parser.Feed("P>设计书")));

			var completion = parser.Complete();

			CollectionAssert.AreEqual(new[] { "设计书" }, Texts(completion.Items));
			CollectionAssert.AreEqual(new[] { 1 }, Indexes(completion.Items));
			Assert.IsTrue(completion.IsValid);
		}

		[TestMethod]
		public void Delimited_FinalSegmentEmittedOnComplete()
		{
			var parser = AiIncrementalReplyParser.CreateDelimited(expectedCount: 3);

			var items = parser.Feed("一<SEP>二<SEP>三");

			CollectionAssert.AreEqual(new[] { "一", "二" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0, 1 }, Indexes(items));

			var completion = parser.Complete();

			CollectionAssert.AreEqual(new[] { "三" }, Texts(completion.Items));
			CollectionAssert.AreEqual(new[] { 2 }, Indexes(completion.Items));
			Assert.IsTrue(completion.IsValid);
		}

		[TestMethod]
		public void Delimited_CountMismatchOnComplete_ReturnsFalse()
		{
			var parser = AiIncrementalReplyParser.CreateDelimited(expectedCount: 3);

			CollectionAssert.AreEqual(new[] { "一" }, Texts(parser.Feed("一<SEP>二")));

			var completion = parser.Complete();

			CollectionAssert.AreEqual(new[] { "二" }, Texts(completion.Items));
			Assert.IsFalse(completion.IsValid);
		}

		[TestMethod]
		public void Delimited_IgnoresProseAroundItems()
		{
			var parser = AiIncrementalReplyParser.CreateDelimited(expectedCount: 2);

			CollectionAssert.AreEqual(new[] { "文档" }, Texts(parser.Feed("好的，结果如下：\n文档<SEP>设计书\n下面是说明。")));

			var completion = parser.Complete();

			CollectionAssert.AreEqual(new[] { "设计书" }, Texts(completion.Items));
			Assert.IsTrue(completion.IsValid);
		}

		// The stream and the whole reply must agree on which segments are items.
		[TestMethod]
		[DataRow("A<SEP>B", 2)]
		[DataRow("A<SEP><SEP>", 1)]
		[DataRow("<SEP><SEP>A<SEP>", 1)]
		[DataRow("A<SEP><SEP>B", 3)]
		[DataRow("<SEP>A<SEP>B<SEP><SEP>", 2)]
		[DataRow("A", 1)]
		public void Delimited_AgreesWithTheWholeBodyParser(string reply, int expectedCount)
		{
			var parser = AiIncrementalReplyParser.CreateDelimited(expectedCount);

			var items = new List<AiStreamItem>(parser.Feed(reply));
			var completion = parser.Complete();
			items.AddRange(completion.Items);

			bool isWholeBodyValid = AiReplyParser.TryParseDelimited(reply, expectedCount, out var segments);

			Assert.AreEqual(isWholeBodyValid, completion.IsValid);

			if (isWholeBodyValid)
				CollectionAssert.AreEqual(segments.ToArray(), Texts(items));
		}

		[TestMethod]
		public void Json_EmitsObjectWhenBraceCloses()
		{
			var parser = AiIncrementalReplyParser.CreateJsonObjects(AiReplyText.Translation, expectedCount: 2);

			Assert.AreEqual(0, parser.Feed("[{\"i\":0,\"t\":\"文档\"").Count);
			CollectionAssert.AreEqual(new[] { "文档" }, Texts(parser.Feed("},{\"i\":1,\"t\":\"含 } 的名")));

			// The brace inside the name does not end the object.
			var items = parser.Feed("字\"}]");

			CollectionAssert.AreEqual(new[] { "含 } 的名字" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 1 }, Indexes(items));

			var completion = parser.Complete();

			Assert.AreEqual(0, completion.Items.Count);
			Assert.IsTrue(completion.IsValid);
		}

		[TestMethod]
		public void Json_IgnoresProseBeforeArray()
		{
			var parser = AiIncrementalReplyParser.CreateJsonObjects(AiReplyText.Summary, expectedCount: 1);

			var items = parser.Feed("好的，结果如下：[共 1 项]\n[{\"i\":0,\"s\":\"项目文档\"}]");

			CollectionAssert.AreEqual(new[] { "项目文档" }, Texts(items));
			Assert.IsTrue(parser.Complete().IsValid);
		}

		[TestMethod]
		public void Json_MalformedObject_IsSkipped()
		{
			var parser = AiIncrementalReplyParser.CreateJsonObjects(AiReplyText.Translation, expectedCount: 3);

			var items = parser.Feed("[{\"i\":0,\"t\":\"文档\"},{\"i\":1,\"t\":},{\"i\":2,\"t\":\"设计书\"}]");

			CollectionAssert.AreEqual(new[] { "文档", "设计书" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0, 2 }, Indexes(items));
			Assert.IsTrue(parser.Complete().IsValid);
		}

		[TestMethod]
		public void Json_OutOfRangeAndDuplicateIndex_IsSkipped()
		{
			var parser = AiIncrementalReplyParser.CreateJsonObjects(AiReplyText.Translation, expectedCount: 2);

			var items = parser.Feed("[{\"i\":0,\"t\":\"文档\"},{\"i\":0,\"t\":\"重复\"},{\"i\":7,\"t\":\"越界\"}]");

			CollectionAssert.AreEqual(new[] { "文档" }, Texts(items));
			CollectionAssert.AreEqual(new[] { 0 }, Indexes(items));
			Assert.IsTrue(parser.Complete().IsValid);
		}

		[TestMethod]
		public void Json_WithoutArray_IsNotValid()
		{
			var parser = AiIncrementalReplyParser.CreateJsonObjects(AiReplyText.Translation, expectedCount: 1);

			Assert.AreEqual(0, parser.Feed("抱歉，我无法翻译。").Count);
			Assert.IsFalse(parser.Complete().IsValid);
		}

		private static string[] Texts(IReadOnlyList<AiStreamItem> items)
			=> [.. items.Select(item => item.Text)];

		private static int[] Indexes(IReadOnlyList<AiStreamItem> items)
			=> [.. items.Select(item => item.Index)];
	}
}
