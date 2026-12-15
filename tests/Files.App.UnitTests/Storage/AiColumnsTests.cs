// Copyright (c) Files Community
// Licensed under the MIT License.

using CommunityToolkit.Mvvm.DependencyInjection;
using Files.App;
using Files.App.Data.Contracts;
using Files.App.Data.Items;
using Files.App.Services.Settings;
using Files.App.Utils;
using Files.App.Utils.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace Files.App.UnitTests.Storage
{
	[TestClass]
	public class AiColumnsTests
	{
		// The pending tooltip resolves a localized resource, whose static initializer needs
		// IFoldersSettingsService from the process-wide container (configurable exactly once).
		[ClassInitialize]
		public static void ClassInitialize(TestContext context)
		{
			if (IsServiceRegistered<IFoldersSettingsService>())
				return;

			var root = Path.Combine(Path.GetTempPath(), "files-ai-columns-tests-" + Guid.NewGuid().ToString("N"));
			AppRuntime.Initialize(DistributionKind.Portable, root);
			Directory.CreateDirectory(AppRuntime.Current.SettingsDirectory);

			var userSettings = new UserSettingsService();
			try
			{
				Ioc.Default.ConfigureServices(new ServiceCollection()
					.AddSingleton<IUserSettingsService>(userSettings)
					.AddSingleton<ILayoutSettingsService>(new LayoutSettingsService(userSettings.GetSharingContext()))
					.AddSingleton<IFoldersSettingsService>(new FoldersSettingsService(userSettings.GetSharingContext()))
					.AddSingleton<IFileTagsSettingsService>(new FileTagsSettingsService())
					.BuildServiceProvider());
			}
			catch (InvalidOperationException)
			{
				// Another class already configured the container
			}
		}

		private static bool IsServiceRegistered<TService>()
		{
			try
			{
				return Ioc.Default.GetService(typeof(TService)) is not null;
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		}

		[TestMethod]
		public void AiTranslatedNameColumn_ReadsItemPropertyAndDeclaresDependencies()
		{
			var item = new ListedItem { ItemPath = @"C:\a", ItemNameRaw = "docs" };
			var definition = DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiTranslatedName);
			Assert.IsNotNull(definition);
			Assert.IsNull(definition.GetText!(item));
			item.TranslatedName = "文档";
			Assert.AreEqual("文档", definition.GetText!(item));
			CollectionAssert.Contains(definition.TextProperties!, nameof(ListedItem.TranslatedName));
			CollectionAssert.Contains(definition.TextProperties!, nameof(ListedItem.TranslatedNameError));
		}

		[TestMethod]
		public void AiSummaryColumn_ToolTipPrefersErrorThenPending()
		{
			var item = new ListedItem { ItemPath = @"C:\a", ItemNameRaw = "a.pdf" };
			var definition = DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiSummary)!;
			item.AiSummaryError = "HTTP 503";
			Assert.AreEqual("HTTP 503", definition.GetToolTip!(item));
			item.AiSummaryError = null;
			item.IsAiSummaryPending = true;
			Assert.IsFalse(string.IsNullOrEmpty(definition.GetToolTip!(item)));
		}

		[TestMethod]
		public void AiColumns_AreHiddenByDefaultAndSortable()
		{
			Assert.IsFalse(DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiTranslatedName)!.IsVisibleByDefault);
			Assert.IsFalse(DetailsLayoutColumnDefinitions.Get(DetailsLayoutColumnIds.AiSummary)!.IsVisibleByDefault);
			var item = new ListedItem { ItemPath = @"C:\a", ItemNameRaw = "docs", TranslatedName = "文档" };
			Assert.AreEqual("文档", ColumnValueHelper.GetValue(item, DetailsLayoutColumnIds.AiTranslatedName));
		}
	}
}
