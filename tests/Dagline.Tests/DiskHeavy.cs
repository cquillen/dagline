using Dagline.TestSupport;

namespace Dagline.Tests;

/// <summary>
/// The key of the tests in one test project that are about durability and heavy on the disk, which take it in turns:
/// <c>[NotInParallel(DiskHeavy.Key)]</c>.
/// </summary>
/// <remarks>
/// <para>
/// A test of what survives a power cut flushes journal files to the disk, and one that continues every cut of such a journal
/// flushes hundreds of times, so on a slow disk such as a hosted Windows runner's it is bound by the disk and not by the test.
/// When several such tests share the disk each ends only when nearly all of them have, and together they pass the 30-second
/// timeout. Taking turns, each ends after its own share.
/// </para>
/// <para>
/// A test that runs on a real journal but is not about durability uses <see cref="QuickJournal"/>, which makes no flush, and needs
/// no mark.
/// </para>
/// </remarks>
public static class DiskHeavy
{
    /// <summary>The key passed to <c>NotInParallel</c>.</summary>
    public const string Key = "heavy on the disk";
}
