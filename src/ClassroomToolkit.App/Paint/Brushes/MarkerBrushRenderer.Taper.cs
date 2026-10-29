using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace ClassroomToolkit.App.Paint.Brushes;

// 收锋与抬笔终稿组合：从 MarkerBrushRenderer 分出的 partial（hotspot 行预算 1200）。
// 块级整段收锋会叠加成周期性凹带，故收锋只允许作用于真实起笔/收笔两端，
// 收锋长度按全笔弧长；分块/尾窗构建一律不收锋，抬笔时由头/尾片补齐。
internal sealed partial class MarkerBrushRenderer
{
    /// <summary>
    /// 已烘焙进 <see cref="_previewBaseGeometry"/> 的各块末端点索引（_points 坐标、排他）。
    /// 抬笔终稿按这些边界整块替换头/尾块，避免未收锋块在并集下遮蔽收锋片。
    /// </summary>
    private readonly List<int> _previewBaseChunkEndIndices = new();

    /// <summary>
    /// 收锋施加边。分块/尾窗构建各自是子区间，对其独立整段收锋会把每
    /// PreviewBaseRefreshStride 点一个的周期性凹带烧进预览与终稿；只有
    /// 全笔两端（真实起笔/收笔）才允许施加对应边的收锋，收锋长度按全笔弧长。
    /// </summary>
    [Flags]
    private enum MarkerTaperEdges
    {
        None = 0,
        Start = 1,
        End = 2,
        Both = Start | End
    }

    // 抬笔终稿 = 头片(仅起锋) ∪ 中段基座块(无锋) ∪ 尾片(仅收锋)。
    // 块级整段收锋会叠加成周期性宽度凹带并经序列化落盘，故块构建一律不收锋；
    // 头/尾片在此按全笔弧长收锋补齐。替换边界必须落在块边界：收锋片弧长 ≥ 收锋长度，
    // 保证边界处已是全宽，与相邻未收锋块在 Nonzero 并集下无缝衔接。
    private GeometryGroup? ComposeFinalGeometryFromPreviewBase()
    {
        var ends = _previewBaseChunkEndIndices;
        if (_previewBaseGeometry == null || ends.Count == 0)
        {
            return null;
        }

        int count = _points.Count;
        var distances = BuildSourcePrefixArcLengths();
        double globalExtent = distances[count - 1];
        if (globalExtent <= 0.01)
        {
            return null;
        }

        double maxTaper = _baseSize * _config.MaxTaperLengthFactor;
        double taperLength = Math.Min(globalExtent * _config.TaperLengthRatio, maxTaper);
        if (taperLength <= 0.1)
        {
            // 收锋长度可忽略：退化为旧基座+尾窗组合。
            var tailOnly = BuildPreviewGeometryForRange(Math.Max(0, _previewBasePointCount - 3), count);
            var plain = new GeometryGroup { FillRule = FillRule.Nonzero };
            plain.Children.Add(_previewBaseGeometry);
            if (tailOnly != null)
            {
                plain.Children.Add(tailOnly);
            }

            if (plain.CanFreeze)
            {
                plain.Freeze();
            }

            return plain;
        }

        // 头部切点：第一个累计弧长 ≥ 收锋长度的块末端；不足（收锋长于全部基座块）则退化回落。
        int headChunkCut = -1;
        for (int i = 0; i < ends.Count; i++)
        {
            if (distances[Math.Min(ends[i], count) - 1] >= taperLength)
            {
                headChunkCut = i;
                break;
            }
        }

        if (headChunkCut < 0)
        {
            return null;
        }

        // 尾部切点：最后一个"起点到笔尾弧长 ≥ 收锋长度"的块起点；与头部切点重叠则退化回落。
        int tailChunkStart = -1;
        for (int i = ends.Count - 1; i >= 0; i--)
        {
            int chunkStart = i == 0 ? 0 : Math.Max(0, ends[i - 1] - 3);
            if (distances[count - 1] - distances[Math.Min(chunkStart, count - 1)] >= taperLength)
            {
                tailChunkStart = chunkStart;
                break;
            }
        }

        int headEnd = ends[headChunkCut];
        if (tailChunkStart < 0 || headEnd > tailChunkStart)
        {
            return null;
        }

        var head = BuildPreviewGeometryForRange(0, headEnd, MarkerTaperEdges.Start, globalExtent);
        var tail = BuildPreviewGeometryForRange(tailChunkStart, count, MarkerTaperEdges.End, globalExtent);
        if (head == null || tail == null)
        {
            return null;
        }

        var combined = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int i = 0; i < ends.Count; i++)
        {
            int chunkStart = i == 0 ? 0 : Math.Max(0, ends[i - 1] - 3);
            if (i <= headChunkCut || chunkStart >= tailChunkStart)
            {
                continue;
            }

            combined.Children.Add(_previewBaseGeometry.Children[i]);
        }

        combined.Children.Add(head);
        combined.Children.Add(tail);
        if (combined.CanFreeze)
        {
            combined.Freeze();
        }

        return combined;
    }

    private double[] BuildSourcePrefixArcLengths()
    {
        var distances = new double[_points.Count];
        for (int i = 1; i < _points.Count; i++)
        {
            distances[i] = distances[i - 1] + (_points[i].Position - _points[i - 1].Position).Length;
        }

        return distances;
    }

    private void ApplyTaper(List<MarkerPoint> samples, MarkerTaperEdges edges, double? extentLength)
    {
        if (samples.Count < 2 || edges == MarkerTaperEdges.None)
        {
            return;
        }
        double total = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            total += (samples[i].Position - samples[i - 1].Position).Length;
        }
        if (total <= 0.01)
        {
            return;
        }
        double maxTaper = _baseSize * _config.MaxTaperLengthFactor;
        // extentLength 为全笔弧长（抬笔头/尾片按全局口径收锋）；缺省按本区间总长（全量构建）。
        double taperLength = Math.Min((extentLength ?? total) * _config.TaperLengthRatio, maxTaper);
        if (taperLength <= 0.1)
        {
            return;
        }

        double accumulated = 0;
        var distances = new double[samples.Count];
        distances[0] = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            accumulated += (samples[i].Position - samples[i - 1].Position).Length;
            distances[i] = accumulated;
        }

        bool taperStart = (edges & MarkerTaperEdges.Start) != 0;
        bool taperEnd = (edges & MarkerTaperEdges.End) != 0;
        for (int i = 0; i < samples.Count; i++)
        {
            double startDist = distances[i];
            double endDist = total - distances[i];
            double width = samples[i].Width;

            if (taperStart && startDist < taperLength)
            {
                double t = Smoothstep(startDist / taperLength);
                width *= Lerp(_config.StartTaperFactor, 1.0, t);
            }
            if (taperEnd && endDist < taperLength)
            {
                double t = Smoothstep(endDist / taperLength);
                width *= Lerp(_config.EndTaperFactor, 1.0, t);
            }
            samples[i] = new MarkerPoint(samples[i].Position, width);
        }
    }
}
