// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class MindMapCollapseAllAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.MindMapCollapseAll.GetLocalizedResource();

		public string Description
			=> Strings.MindMapCollapseAllDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE70E");

		public ActionCategory Category
			=> ActionCategory.Layout;

		public bool IsExecutable
			=> context.ShellPage?.SlimContentPage is MindMapLayoutPage;

		public MindMapCollapseAllAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			if (context.ShellPage?.SlimContentPage is MindMapLayoutPage page)
				page.CollapseAll();

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageLayoutType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}

	[GeneratedRichCommand]
	internal sealed partial class MindMapExpandAllAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.MindMapExpandAll.GetLocalizedResource();

		public string Description
			=> Strings.MindMapExpandAllDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE70D");

		public ActionCategory Category
			=> ActionCategory.Layout;

		public bool IsExecutable
			=> context.ShellPage?.SlimContentPage is MindMapLayoutPage;

		public MindMapExpandAllAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (context.ShellPage?.SlimContentPage is MindMapLayoutPage page)
				await page.ExpandAllAsync();
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageLayoutType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}

	[GeneratedRichCommand]
	internal sealed partial class MindMapGoToRootAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.MindMapGoToRoot.GetLocalizedResource();

		public string Description
			=> Strings.MindMapGoToRootDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE80F");

		public ActionCategory Category
			=> ActionCategory.Layout;

		public bool IsExecutable
			=> context.ShellPage?.SlimContentPage is MindMapLayoutPage;

		public MindMapGoToRootAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public Task ExecuteAsync(object? parameter = null)
		{
			if (context.ShellPage?.SlimContentPage is MindMapLayoutPage page)
				page.ScrollToRoot();

			return Task.CompletedTask;
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageLayoutType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}

	[GeneratedRichCommand]
	internal sealed partial class MindMapExportAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.MindMapExportMarkdown.GetLocalizedResource();

		public string Description
			=> Strings.MindMapExportMarkdownDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8E5");

		public ActionCategory Category
			=> ActionCategory.Layout;

		public bool IsExecutable
			=> context.ShellPage?.SlimContentPage is MindMapLayoutPage;

		public MindMapExportAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (await MindMapExportFile.GetReadyPageAsync(context) is not { Tree: { } tree } page)
				return;

			var text = MindMapExporter.ExportMarkdown(tree, page.ShowsAiLines, page.GetPropertyTexts);

			try
			{
				var file = await MindMapExportFile.PickAsync(tree.Root.Name, "Markdown", ".md");

				// The picker answers with null when the save is cancelled
				if (file is null)
					return;

				await FileIO.WriteTextAsync(file, text, UnicodeEncoding.Utf8);
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException or InvalidOperationException)
			{
				App.Logger.LogWarning(ex, "Mind map export failed");
			}
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageLayoutType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}

	[GeneratedRichCommand]
	internal sealed partial class MindMapExportSvgAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.MindMapExportSvg.GetLocalizedResource();

		public string Description
			=> Strings.MindMapExportSvgDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8E5");

		public ActionCategory Category
			=> ActionCategory.Layout;

		public bool IsExecutable
			=> context.ShellPage?.SlimContentPage is MindMapLayoutPage;

		public MindMapExportSvgAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (await MindMapExportFile.GetReadyPageAsync(context) is not { Tree: { } tree } page)
				return;

			var text = page.ExportSvg();

			if (text is null)
				return;

			try
			{
				var file = await MindMapExportFile.PickAsync(tree.Root.Name, "SVG", ".svg");

				if (file is null)
					return;

				await FileIO.WriteTextAsync(file, text, UnicodeEncoding.Utf8);
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException or InvalidOperationException)
			{
				App.Logger.LogWarning(ex, "Mind map export failed");
			}
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageLayoutType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}

	[GeneratedRichCommand]
	internal sealed partial class MindMapExportPngAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;

		public string Label
			=> Strings.MindMapExportPng.GetLocalizedResource();

		public string Description
			=> Strings.MindMapExportPngDescription.GetLocalizedResource();

		public RichGlyph Glyph
			=> new(baseGlyph: "\uE8E5");

		public ActionCategory Category
			=> ActionCategory.Layout;

		public bool IsExecutable
			=> context.ShellPage?.SlimContentPage is MindMapLayoutPage;

		public MindMapExportPngAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			context.PropertyChanged += Context_PropertyChanged;
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (await MindMapExportFile.GetReadyPageAsync(context) is not { Tree: { } tree } page)
				return;

			var bytes = await page.ExportPngAsync();

			if (bytes is null || context.ShellPage?.SlimContentPage != page || page.Tree != tree)
				return;

			try
			{
				var file = await MindMapExportFile.PickAsync(tree.Root.Name, "PNG", ".png");

				if (file is null)
					return;

				await FileIO.WriteBytesAsync(file, bytes);
			}
			catch (Exception ex) when (ex is SystemIO.IOException or UnauthorizedAccessException or InvalidOperationException)
			{
				App.Logger.LogWarning(ex, "Mind map export failed");
			}
		}

		private void Context_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(IContentPageContext.ShellPage) or nameof(IContentPageContext.PageLayoutType))
				OnPropertyChanged(nameof(IsExecutable));
		}
	}

	// The file an export of a mind map is saved to
	internal static class MindMapExportFile
	{
		public static async Task<MindMapLayoutPage?> GetReadyPageAsync(IContentPageContext context)
		{
			if (context.ShellPage?.SlimContentPage is not MindMapLayoutPage page || page.Tree is not { } tree)
				return null;

			if (!await page.EnsurePropertiesLoadedAsync() || context.ShellPage?.SlimContentPage != page || page.Tree != tree)
				return null;

			return page;
		}

		public static async Task<StorageFile?> PickAsync(string folderName, string kind, string extension)
		{
			var picker = new FileSavePicker();
			WinRT.Interop.InitializeWithWindow.Initialize(picker, MainWindow.Instance.WindowHandle);

			// A name may hold characters a file name cannot, such as the colon of a drive's "C:"
			var invalidChars = SystemIO.Path.GetInvalidFileNameChars();
			picker.SuggestedFileName = $"{string.Concat(folderName.Select(c => Array.IndexOf(invalidChars, c) >= 0 ? '_' : c))}_{Strings.MindMapExportFileSuffix.GetLocalizedResource()}_{DateTime.Now:yyyyMMdd}";
			picker.FileTypeChoices.Add(kind, [extension]);

			return await picker.PickSaveFileAsync();
		}
	}
}
