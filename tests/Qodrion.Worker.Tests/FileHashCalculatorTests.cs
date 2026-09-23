using Qodrion.Worker.Analyzers;
using Xunit;

namespace Qodrion.Worker.Tests;

public class FileHashCalculatorTests
{
    [Fact]
    public async Task Compute_ReturnsStableHashForUnchangedFile()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-hash-");
        try
        {
            var file = Path.Combine(dir.FullName, "a.txt");
            await File.WriteAllTextAsync(file, "hello");

            var first = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);
            var second = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            Assert.Equal(first[file], second[file]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Compute_DifferentContent_ProducesDifferentHash()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-hash-");
        try
        {
            var file = Path.Combine(dir.FullName, "a.txt");
            await File.WriteAllTextAsync(file, "hello");
            var before = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            await File.WriteAllTextAsync(file, "hello world");
            var after = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            Assert.NotEqual(before[file], after[file]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DiffChanged_UnchangedFile_IsNotReported()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-hash-");
        try
        {
            var file = Path.Combine(dir.FullName, "a.txt");
            await File.WriteAllTextAsync(file, "hello");
            var previous = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);
            var current = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            var changed = FileHashCalculator.DiffChanged(current, previous);

            Assert.DoesNotContain(file, changed);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DiffChanged_ModifiedFile_IsReported()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-hash-");
        try
        {
            var file = Path.Combine(dir.FullName, "a.txt");
            await File.WriteAllTextAsync(file, "hello");
            var previous = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            await File.WriteAllTextAsync(file, "changed");
            var current = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            var changed = FileHashCalculator.DiffChanged(current, previous);

            Assert.Contains(file, changed);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DiffChanged_NewFile_IsReportedAsChanged()
    {
        var dir = Directory.CreateTempSubdirectory("qodrion-hash-");
        try
        {
            var existing = Path.Combine(dir.FullName, "a.txt");
            await File.WriteAllTextAsync(existing, "hello");
            var previous = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            var newFile = Path.Combine(dir.FullName, "b.txt");
            await File.WriteAllTextAsync(newFile, "new");
            var current = FileHashCalculator.Compute(dir.FullName, ignoreRules: null);

            var changed = FileHashCalculator.DiffChanged(current, previous);

            Assert.Contains(newFile, changed);
            Assert.DoesNotContain(existing, changed);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
