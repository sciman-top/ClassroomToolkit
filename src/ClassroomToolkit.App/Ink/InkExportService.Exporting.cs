using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Windows.Media.Imaging;
using ClassroomToolkit.App.Photos;

namespace ClassroomToolkit.App.Ink;

public sealed partial class InkExportService
{
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "PdfDocumentHost is disposed in an unconditional finally block after open succeeds; open failures return before ownership is established.")]
    private static void ExportPdfFile(string sourcePath, InkDocumentData? inkDoc, InkExportOptions options, InkExportRunResult result)
    {
        var exportDir = GetExportDirectory(sourcePath);
        var manifest = InkExportManifestUtilities.LoadExportManifest(exportDir);
        var manifestDirty = false;

        var pagesWithInk = (inkDoc?.Pages ?? new List<InkPageData>())
            .Where(p => p.PageIndex >= 1 && p.Strokes != null && p.Strokes.Count > 0)
            .GroupBy(p => p.PageIndex)
            .Select(g => g.OrderByDescending(x => x.UpdatedAt).First())
            .OrderBy(p => p.PageIndex)
            .ToList();

        var expectedOutputFileNames = new HashSet<string>(
            pagesWithInk
                .Select(p => Path.GetFileName(BuildOutputPath(sourcePath, p.PageIndex, isPdf: true, options))),
            StringComparer.OrdinalIgnoreCase);
        manifestDirty |= CleanupStaleCompositeOutputsForSource(sourcePath, exportDir, expectedOutputFileNames, manifest);
        if (pagesWithInk.Count == 0)
        {
            if (manifestDirty)
            {
                InkExportManifestUtilities.SaveExportManifest(exportDir, manifest);
            }
            return;
        }

        PdfDocumentHost? pdfDoc;
        try
        {
            pdfDoc = PdfDocumentHost.Open(sourcePath);
        }
        catch (Exception ex) when (AppGlobalExceptionHandling.IsNonFatal(ex))
        {
            if (manifestDirty)
            {
                InkExportManifestUtilities.SaveExportManifest(exportDir, manifest);
            }
            return;
        }

        try
        {
            int pageCount = pdfDoc.PageCount;
            if (pageCount <= 0)
            {
                if (manifestDirty)
                {
                    InkExportManifestUtilities.SaveExportManifest(exportDir, manifest);
                }
                return;
            }

            pagesWithInk = pagesWithInk
                .Where(p => p.PageIndex <= pageCount)
                .ToList();
            expectedOutputFileNames = new HashSet<string>(
                pagesWithInk
                    .Select(p => Path.GetFileName(BuildOutputPath(sourcePath, p.PageIndex, isPdf: true, options))),
                StringComparer.OrdinalIgnoreCase);
            manifestDirty |= CleanupStaleCompositeOutputsForSource(sourcePath, exportDir, expectedOutputFileNames, manifest);
            if (pagesWithInk.Count == 0)
            {
                if (manifestDirty)
                {
                    InkExportManifestUtilities.SaveExportManifest(exportDir, manifest);
                }
                return;
            }

            Directory.CreateDirectory(exportDir);

            var dpiScale = Math.Max(0.0001, options.Dpi / 96.0);
            foreach (var page in pagesWithInk)
            {
                var pageIndex = page.PageIndex;
                var outputPath = BuildOutputPath(sourcePath, pageIndex, isPdf: true, options);
                var pageFingerprint = BuildExportFingerprint(sourcePath, pageIndex, page.Strokes, options);
                if (ShouldSkipExport(outputPath, pageFingerprint, manifest))
                {
                    result.OutputPaths.Add(outputPath);
                    result.SkippedCount++;
                    continue;
                }

                // pagesWithInk 已按 PageIndex 去重，单页渲染完直接合成落盘并释放位图引用，
                // 避免并发导出大 PDF 时在内存常驻整份高 DPI 位图。
                var background = RenderPdfPageSafely(pdfDoc, pageIndex, options.Dpi);
                if (background == null)
                {
                    result.FailedCount++;
                    continue;
                }

                var strokes = AdaptStrokesForBackground(page.Strokes, background, fallbackScale: dpiScale);
                var outputBitmap = CompositeImage(background, strokes);

                SaveImage(outputBitmap, outputPath, options);
                manifest[InkExportManifestUtilities.GetManifestKey(outputPath)] = pageFingerprint;
                manifestDirty = true;
                result.OutputPaths.Add(outputPath);
                result.ExportedCount++;
            }

            if (manifestDirty)
            {
                InkExportManifestUtilities.SaveExportManifest(exportDir, manifest);
            }
        }
        finally
        {
            pdfDoc.Dispose();
        }
    }

    private static void ExportImageFile(string sourcePath, InkDocumentData? inkDoc, InkExportOptions options, InkExportRunResult result)
    {
        var background = LoadImage(sourcePath);
        if (background == null)
        {
            result.FailedCount++;
            return;
        }

        var rawStrokes = inkDoc?.Pages.FirstOrDefault(p => p.PageIndex == 1)?.Strokes
                      ?? inkDoc?.Pages.FirstOrDefault()?.Strokes;

        // 指纹只依赖原图/原始笔画/选项，先于合成判定：命中跳过时免付一次整页 CompositeImage
        //（与 PDF 分页导出的先查后合成顺序一致）。
        var exportDir = GetExportDirectory(sourcePath);
        Directory.CreateDirectory(exportDir);
        var manifest = InkExportManifestUtilities.LoadExportManifest(exportDir);
        var outputPath = BuildOutputPath(sourcePath, 1, isPdf: false, options);
        var fingerprintSourceStrokes = rawStrokes ?? new List<InkStrokeData>();
        var pageFingerprint = BuildExportFingerprint(sourcePath, 1, fingerprintSourceStrokes, options);
        if (ShouldSkipExport(outputPath, pageFingerprint, manifest))
        {
            result.OutputPaths.Add(outputPath);
            result.SkippedCount++;
            return;
        }

        var strokes = AdaptStrokesForBackground(rawStrokes, background, fallbackScale: 1.0);
        BitmapSource outputBitmap;
        if (strokes.Count > 0)
        {
            outputBitmap = CompositeImage(background, strokes);
        }
        else
        {
            // Even if no ink, still export (user request: export all pages including without ink)
            outputBitmap = background;
        }

        SaveImage(outputBitmap, outputPath, options);
        manifest[InkExportManifestUtilities.GetManifestKey(outputPath)] = pageFingerprint;
        InkExportManifestUtilities.SaveExportManifest(exportDir, manifest);
        result.OutputPaths.Add(outputPath);
        result.ExportedCount++;
    }
}
