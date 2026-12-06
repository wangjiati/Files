// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App;
using Files.App.Data.Contracts;
using Files.App.Helpers;
using Files.App.Services.Settings;
using Files.App.Utils.Serialization.Implementation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace Files.App.UnitTests.MindMap
{
	[TestClass]
	public sealed class MindMapSettingsTests
	{
		private TemporaryDirectory _directory = null!;

		[TestInitialize]
		public void Initialize()
		{
			_directory = new TemporaryDirectory();
			AppRuntime.Initialize(DistributionKind.Portable, _directory.Path);
			Directory.CreateDirectory(AppRuntime.Current.SettingsDirectory);
		}

		[TestCleanup]
		public void Cleanup()
		{
			AppRuntime.Reset();
			_directory.Dispose();
		}

		private static ILayoutSettingsService LoadSettings()
		{
			// Settings writes are debounced: flush pending writes so a fresh service
			// instance (like a restarted app) reads them from disk.
			SettingsFlushDebouncer.FlushAll();

			return new LayoutSettingsService(new UserSettingsService().GetSharingContext());
		}

		[TestMethod]
		public void MindMapInitialDepth_DefaultsToThree_AndIsClampedToOneThroughSixteen()
		{
			var settings = LoadSettings();
			Assert.AreEqual(3, settings.MindMapInitialDepth);

			settings.MindMapInitialDepth = 99;
			Assert.AreEqual(16, settings.MindMapInitialDepth);

			settings.MindMapInitialDepth = 0;
			Assert.AreEqual(1, settings.MindMapInitialDepth);

			settings.MindMapInitialDepth = 12;
			Assert.AreEqual(12, LoadSettings().MindMapInitialDepth);
		}

		[TestMethod]
		public void MindMapZoomLevel_IsClampedToTheFiveSteps()
		{
			var settings = LoadSettings();

			settings.MindMapZoomLevel = (MindMapZoomLevel)99;
			Assert.AreEqual(MindMapZoomLevel.Relaxed130, settings.MindMapZoomLevel);
			Assert.AreEqual(MindMapZoomLevel.Relaxed130, LoadSettings().MindMapZoomLevel);

			settings.MindMapZoomLevel = (MindMapZoomLevel)(-1);
			Assert.AreEqual(MindMapZoomLevel.Compact75, settings.MindMapZoomLevel);
		}

		[TestMethod]
		public void MindMapSettings_Defaults()
		{
			var settings = LoadSettings();
			Assert.AreEqual(MindMapZoomLevel.Normal100, settings.MindMapZoomLevel);
			Assert.IsFalse(settings.MindMapBranchColors);
		}

		private sealed class TemporaryDirectory : IDisposable
		{
			public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"Files.Tests.{Guid.NewGuid():N}");

			public TemporaryDirectory()
			{
				Directory.CreateDirectory(Path);
			}

			public void Dispose()
			{
				Directory.Delete(Path, true);
			}
		}
	}
}
