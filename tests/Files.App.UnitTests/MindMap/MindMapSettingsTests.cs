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
		public void NodePropertiesStartEmptyAndKeepOrderAndPosition()
		{
			var settings = LoadSettings();
			Assert.AreEqual(0, MindMapPropertySettings.Decode(settings.MindMapProperties).Count);
			Assert.AreEqual(MindMapPropertyPosition.Bottom, settings.MindMapPropertyPosition);

			settings.MindMapProperties = ["System.Size|Right", "System.Author", "System.Photo.DateTaken|Top"];
			settings.MindMapPropertyPosition = MindMapPropertyPosition.Left;

			var loaded = LoadSettings();
			CollectionAssert.AreEqual(settings.MindMapProperties, loaded.MindMapProperties);
			Assert.AreEqual(MindMapPropertyPosition.Left, loaded.MindMapPropertyPosition);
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
		public void MindMapMaxRows_DefaultToEight_AndAreClampedToOneThroughHundred()
		{
			var settings = LoadSettings();
			Assert.AreEqual(MindMapTree.DefaultFileCap, settings.MindMapMaxFileRows);
			Assert.AreEqual(MindMapTree.DefaultFolderCap, settings.MindMapMaxFolderRows);

			settings.MindMapMaxFileRows = 500;
			Assert.AreEqual(MindMapTree.MaxFileCap, settings.MindMapMaxFileRows);

			settings.MindMapMaxFileRows = 0;
			Assert.AreEqual(MindMapTree.MinFileCap, settings.MindMapMaxFileRows);

			settings.MindMapMaxFolderRows = 500;
			Assert.AreEqual(MindMapTree.MaxFolderCap, settings.MindMapMaxFolderRows);

			settings.MindMapMaxFolderRows = 0;
			Assert.AreEqual(MindMapTree.MinFolderCap, settings.MindMapMaxFolderRows);

			settings.MindMapMaxFileRows = 24;
			settings.MindMapMaxFolderRows = 12;
			var loaded = LoadSettings();
			Assert.AreEqual(24, loaded.MindMapMaxFileRows);
			Assert.AreEqual(12, loaded.MindMapMaxFolderRows);
		}

		[TestMethod]
		public void MindMapZoomPercent_IsClampedToTenThroughThousand()
		{
			var settings = LoadSettings();

			settings.MindMapZoomPercent = 5000;
			Assert.AreEqual(1000d, settings.MindMapZoomPercent);
			Assert.AreEqual(1000d, LoadSettings().MindMapZoomPercent);

			settings.MindMapZoomPercent = 1;
			Assert.AreEqual(10d, settings.MindMapZoomPercent);

			settings.MindMapZoomPercent = 250;
			Assert.AreEqual(250d, LoadSettings().MindMapZoomPercent);
		}

		[TestMethod]
		public void MindMapSettings_Defaults()
		{
			var settings = LoadSettings();
			Assert.AreEqual(100d, settings.MindMapZoomPercent);
			Assert.IsTrue(settings.MindMapBranchColors);
			Assert.AreEqual(MindMapStructure.MindMap, settings.MindMapStructure);
			Assert.AreEqual(MindMapThemePreset.System, settings.MindMapThemePreset);
			Assert.AreEqual(MindMapStyle.DefaultMaxNodeWidth, settings.MindMapMaxNodeWidth);
			Assert.AreEqual(MindMapStyle.DefaultCornerRadius, settings.MindMapCornerRadius);
			Assert.AreEqual(MindMapStyle.DefaultConnectorWidth, settings.MindMapConnectorWidth);
			Assert.AreEqual(MindMapStyle.DefaultBorderWidth, settings.MindMapBorderWidth);
		}

		[TestMethod]
		public void MindMapStructure_AndTheme_AreKept()
		{
			var settings = LoadSettings();

			settings.MindMapStructure = MindMapStructure.Fishbone;
			settings.MindMapThemePreset = MindMapThemePreset.Forest;

			Assert.AreEqual(MindMapStructure.Fishbone, LoadSettings().MindMapStructure);
			Assert.AreEqual(MindMapThemePreset.Forest, LoadSettings().MindMapThemePreset);
		}

		[TestMethod]
		public void MindMapMaxNodeWidth_IsClampedToItsLimits()
		{
			var settings = LoadSettings();

			settings.MindMapMaxNodeWidth = 5000;
			Assert.AreEqual(MindMapStyle.MaxMaxNodeWidth, settings.MindMapMaxNodeWidth);

			settings.MindMapMaxNodeWidth = 1;
			Assert.AreEqual(MindMapStyle.MinMaxNodeWidth, settings.MindMapMaxNodeWidth);

			settings.MindMapMaxNodeWidth = 480;
			Assert.AreEqual(480, LoadSettings().MindMapMaxNodeWidth);
		}

		[TestMethod]
		public void MindMapCornerRadius_IsClampedToItsLimits()
		{
			var settings = LoadSettings();

			settings.MindMapCornerRadius = 99;
			Assert.AreEqual(MindMapStyle.MaxCornerRadius, settings.MindMapCornerRadius);

			settings.MindMapCornerRadius = -5;
			Assert.AreEqual(MindMapStyle.MinCornerRadius, settings.MindMapCornerRadius);

			settings.MindMapCornerRadius = 10;
			Assert.AreEqual(10, LoadSettings().MindMapCornerRadius);
		}

		[TestMethod]
		public void MindMapLineWidths_AreClampedToTheirLimits()
		{
			var settings = LoadSettings();

			settings.MindMapConnectorWidth = 50;
			Assert.AreEqual(MindMapStyle.MaxConnectorWidth, settings.MindMapConnectorWidth);

			settings.MindMapConnectorWidth = 0;
			Assert.AreEqual(MindMapStyle.MinConnectorWidth, settings.MindMapConnectorWidth);

			settings.MindMapBorderWidth = 50;
			Assert.AreEqual(MindMapStyle.MaxBorderWidth, settings.MindMapBorderWidth);

			settings.MindMapBorderWidth = -1;
			Assert.AreEqual(MindMapStyle.MinBorderWidth, settings.MindMapBorderWidth);

			settings.MindMapConnectorWidth = 2.5;
			settings.MindMapBorderWidth = 2;
			Assert.AreEqual(2.5d, LoadSettings().MindMapConnectorWidth);
			Assert.AreEqual(2d, LoadSettings().MindMapBorderWidth);
		}

		[TestMethod]
		public void MindMapDirection_DefaultsToRight_AndIsKept()
		{
			var settings = LoadSettings();
			Assert.AreEqual(MindMapGrowthDirection.Right, settings.MindMapDirection);

			settings.MindMapDirection = MindMapGrowthDirection.Left;
			Assert.AreEqual(MindMapGrowthDirection.Left, LoadSettings().MindMapDirection);
		}

		[TestMethod]
		public void MindMapTimelineSettings_DefaultAndAreKept()
		{
			var settings = LoadSettings();
			Assert.AreEqual(MindMapTimeAxis.Modified, settings.MindMapTimeAxis);
			Assert.AreEqual(MindMapTimelineOrientation.Horizontal, settings.MindMapTimelineOrientation);
			Assert.AreEqual(MindMapTimelineFlow.Forward, settings.MindMapTimelineFlow);
			Assert.AreEqual(MindMapTimelinePlacement.Both, settings.MindMapTimelinePlacement);

			settings.MindMapTimeAxis = MindMapTimeAxis.Created;
			settings.MindMapTimelineOrientation = MindMapTimelineOrientation.Vertical;
			settings.MindMapTimelineFlow = MindMapTimelineFlow.Backward;
			settings.MindMapTimelinePlacement = MindMapTimelinePlacement.Top;

			var loaded = LoadSettings();
			Assert.AreEqual(MindMapTimeAxis.Created, loaded.MindMapTimeAxis);
			Assert.AreEqual(MindMapTimelineOrientation.Vertical, loaded.MindMapTimelineOrientation);
			Assert.AreEqual(MindMapTimelineFlow.Backward, loaded.MindMapTimelineFlow);
			Assert.AreEqual(MindMapTimelinePlacement.Top, loaded.MindMapTimelinePlacement);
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
