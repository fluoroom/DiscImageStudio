using System.IO;
using DiscImageStudio.BluRay;
using DiscImageStudio.Cd;
using DiscImageStudio.Core;
using DiscImageStudio.Dvd;
using DiscImageStudio.Iso;
using DiscImageStudio.Services;
using DiscImageStudio.ViewModels;

/// <summary>Checks the design page's disc-content classification and the capacity estimate
/// derived from the real layout planners: filesystem metadata plus file extents, the usable
/// writable count, and the inner/outer placement arithmetic.</summary>
internal static class DataContentEstimateTests
{
    private const long CdTotalSectors = 333_000;
    private const long CdUsableSectors = 330_000;
    private const double CdInnerMm = 25;
    private const double CdOuterMm = 58;

    internal static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), $"data-content-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            TestClassification(root);
            string data = CreateDataFolder(root);
            TestCdEstimate(data);
            TestDvdEstimate(data);
            TestBluRayEstimate(data);
            TestSizeFormatter();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        Console.WriteLine("data-content-estimate: passed (DVD-Video/audio detection, VIDEO_TS normalization, CD/DVD/BD occupancy, usable capacity, size text)");
    }

    private static void TestClassification(string root)
    {
        string dvd = Path.Combine(root, "dvd");
        string videoTs = Path.Combine(dvd, "VIDEO_TS");
        Directory.CreateDirectory(videoTs);
        File.WriteAllBytes(Path.Combine(videoTs, "VIDEO_TS.IFO"), new byte[64]);
        File.WriteAllBytes(Path.Combine(videoTs, "VTS_01_1.VOB"), new byte[4096]);
        Require(DataContentInspector.Inspect(dvd).Kind == DiscDataContentKind.DvdVideo,
            "VIDEO_TS child is DVD-Video");
        Require(DataContentInspector.Inspect(videoTs).Kind == DiscDataContentKind.DvdVideo,
            "VIDEO_TS folder itself is DVD-Video");
        Require(DataContentInspector.NormalizeSelection(videoTs) == Path.GetFullPath(dvd),
            "VIDEO_TS selection normalizes to its parent");
        Require(DataContentInspector.RequiresInnerStart(DiscDataContentKind.DvdVideo),
            "DVD-Video requires the inner start");

        string audio = Path.Combine(root, "audio");
        Directory.CreateDirectory(audio);
        File.WriteAllBytes(Path.Combine(audio, "one.wav"), new byte[64]);
        File.WriteAllBytes(Path.Combine(audio, "two.flac"), new byte[64]);
        Require(DataContentInspector.Inspect(audio).Kind == DiscDataContentKind.AudioFiles,
            "audio-only folder is recognized");
        Require(!DataContentInspector.RequiresInnerStart(DiscDataContentKind.AudioFiles),
            "audio files do not force a ring");

        File.WriteAllBytes(Path.Combine(audio, "notes.txt"), "mixed"u8.ToArray());
        Require(DataContentInspector.Inspect(audio).Kind == DiscDataContentKind.Files,
            "mixed folder is ordinary files");
        Require(DataContentInspector.Inspect(Path.Combine(root, "missing")).Kind
            == DiscDataContentKind.Files, "missing folder degrades to ordinary files");
    }

    private static string CreateDataFolder(string root)
    {
        string data = Path.Combine(root, "data");
        Directory.CreateDirectory(Path.Combine(data, "nested"));
        File.WriteAllBytes(Path.Combine(data, "payload.bin"),
            Enumerable.Range(0, 70_003).Select(index => (byte)(index * 17)).ToArray());
        File.WriteAllBytes(Path.Combine(data, "nested", "notes.txt"), "capacity estimate"u8.ToArray());
        return data;
    }

    private static void TestCdEstimate(string data)
    {
        CdDiscParameters parameters = new(CdInnerMm, CdOuterMm, CdTotalSectors,
            UsableSectors: CdUsableSectors);
        CdDataLayoutPlan inner = CdDataImageGenerator.PrepareLayout(data, parameters, "GUIDE", false);
        DataRegionPlan innerPlan = Compute(OpticalDiscFamily.CompactDisc, data, false,
            CdTotalSectors, CdUsableSectors, CdInnerMm, CdOuterMm);
        Require(innerPlan.FilesAtOuterRing == false, "CD inner placement flag");
        Require(innerPlan.OccupiedSectors == inner.DataEndLbaExclusive,
            "CD inner occupancy includes metadata and files");
        Require(innerPlan.UsableSectors == CdUsableSectors, "CD usable capacity is reported");
        Require(innerPlan.OccupiedBytes == inner.DataEndLbaExclusive * 2048L,
            "CD occupancy converts logical sectors");
        Require(innerPlan.FileCount == inner.FileCount, "CD file count comes from the layout");
        Require(innerPlan.Fraction is > 0 and < 1, "CD occupancy is a fraction of the usable disc");

        CdDataLayoutPlan outer = CdDataImageGenerator.PrepareLayout(data, parameters, "GUIDE", true);
        DataRegionPlan outerPlan = Compute(OpticalDiscFamily.CompactDisc, data, true,
            CdTotalSectors, CdUsableSectors, CdInnerMm, CdOuterMm);
        long expected = outer.MetadataEndLbaExclusive
            + (outer.DataEndLbaExclusive - outer.FileDataStartLba);
        Require(outerPlan.FilesAtOuterRing, "CD outer placement flag");
        Require(outerPlan.OccupiedSectors == expected,
            "CD outer occupancy excludes the artwork gap");
        Require(outerPlan.Regions.Count == 2, "CD outer guide still marks two zones");
    }

    private static void TestDvdEstimate(string data)
    {
        const uint totalSectors = 4096;
        const uint usableSectors = 4000;
        const double innerMm = 24;
        const double outerMm = 58;
        DvdStreamingOptions options = new(totalSectors, innerMm, outerMm, UsableSectors: usableSectors);

        DvdHybridStreamingPlan inner = DvdStreamingGenerator.PrepareHybrid(data, options, "GUIDE", false);
        DataRegionPlan innerPlan = Compute(OpticalDiscFamily.Dvd, data, false,
            totalSectors, usableSectors, innerMm, outerMm);
        Require(innerPlan.OccupiedSectors == inner.FilesystemEndLbaExclusive,
            "DVD inner occupancy includes metadata and files");
        Require(innerPlan.UsableSectors == usableSectors, "DVD usable capacity is reported");
        Require(innerPlan.FileCount == inner.FileCount, "DVD file count comes from the layout");

        DvdHybridStreamingPlan outer = DvdStreamingGenerator.PrepareHybrid(data, options, "GUIDE", true);
        DataRegionPlan outerPlan = Compute(OpticalDiscFamily.Dvd, data, true,
            totalSectors, usableSectors, innerMm, outerMm);
        long expected = outer.MetadataEndLbaExclusive
            + (outer.FilesystemEndLbaExclusive - outer.FileDataStartLba);
        Require(outerPlan.OccupiedSectors == expected,
            "DVD outer occupancy excludes the artwork gap");
    }

    private static void TestBluRayEstimate(string data)
    {
        const uint totalSectors = 2048;
        const uint usableSectors = 2016;
        const double innerMm = 24;
        const double outerMm = 58;
        BluRayDiscParameters disc = new(totalSectors, 1, innerMm, outerMm,
            UsableSectors: usableSectors);
        BluRayIsoPlan layout = BluRayIsoGenerator.PrepareDrawing(disc, data, "GUIDE");

        DataRegionPlan plan = Compute(OpticalDiscFamily.BluRay, data, false,
            totalSectors, usableSectors, innerMm, outerMm);
        Require(plan.OccupiedSectors == layout.DataEndSectorExclusive - layout.PartitionStartSector,
            "BD occupancy is the UDF partition span");
        Require(plan.FileBytes == layout.FileBytes && plan.FileCount == layout.FileCount,
            "BD file totals come from the UDF layout");
        Require(plan.UsableSectors == usableSectors, "BD usable capacity is reported");
        Require(plan.Fraction is > 0 and < 1, "BD occupancy is a fraction of the usable disc");
    }

    private static void TestSizeFormatter()
    {
        Require(DataSizeFormatter.Format(0) == "0 B", "zero size");
        Require(DataSizeFormatter.Format(1536).EndsWith("KiB", StringComparison.Ordinal),
            "binary units are used");
        Require(DataSizeFormatter.Format(4_700_000_000).EndsWith("GiB", StringComparison.Ordinal),
            "large sizes use GiB");
    }

    private static DataRegionPlan Compute(
        OpticalDiscFamily family, string directory, bool filesAtOuterRing,
        long totalSectors, long usableSectors, double innerMm, double outerMm)
        => DataRegionPlanner.Compute(new DataRegionInputs(family, directory, "GUIDE", filesAtOuterRing,
            totalSectors, usableSectors, innerMm, outerMm, 0, 0, 0))
            ?? throw new InvalidOperationException("Expected a data-region plan.");

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException(what);
        }
    }
}
