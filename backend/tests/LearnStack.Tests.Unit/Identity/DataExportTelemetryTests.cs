using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using FluentAssertions;
using LearnStack.Modules.Identity.Application.DataRequests;
using Xunit;

namespace LearnStack.Tests.Unit.Identity;

/// <summary>Standard 10: the export workflow's instruments carry one closed <c>outcome</c> label and nothing else.</summary>
public sealed class DataExportTelemetryTests
{
    [Fact]
    public void Each_export_and_purge_outcome_is_one_closed_label_and_only_a_stored_bundle_records_its_size()
    {
        var measurements = new ConcurrentQueue<(string Instrument, double Value, string[] Tags)>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meter) =>
            {
                if (instrument.Meter.Name == DataExportTelemetry.MeterName)
                {
                    meter.EnableMeasurementEvents(instrument);
                }
            },
        };
        // Meter callbacks are synchronous. Ignore concurrent job tests on other threads.
        var thread = Environment.CurrentManagedThreadId;
        void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (Environment.CurrentManagedThreadId == thread)
                measurements.Enqueue((instrument.Name, value, [.. Tags(tags)]));
        }

        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        listener.Start();

        DataExportTelemetry.Export(DataExportOutcome.Completed, TimeSpan.FromSeconds(2), 4_321, 2);
        DataExportTelemetry.Export(DataExportOutcome.FailedTooLarge, TimeSpan.FromSeconds(1), 9_999, 1);
        DataExportTelemetry.Export(DataExportOutcome.BlockedHold, TimeSpan.Zero);
        DataExportTelemetry.Export(DataExportOutcome.Cancelled, TimeSpan.Zero, 9_999, 1);
        DataExportTelemetry.Export(DataExportOutcome.NoOp, TimeSpan.Zero);
        DataExportTelemetry.Export(DataExportOutcome.Failed, TimeSpan.Zero);
        DataExportTelemetry.Purge(DataExportPurgeOutcome.Purged);
        DataExportTelemetry.Purge(DataExportPurgeOutcome.NoOp);
        DataExportTelemetry.Purge(DataExportPurgeOutcome.NotDue);
        DataExportTelemetry.Purge(DataExportPurgeOutcome.Failed);

        var recorded = measurements.ToList();
        recorded.Where(entry => entry.Instrument == DataExportTelemetry.ExportCounterName).Select(entry => entry.Tags.Single())
            .Should().Equal("outcome=completed", "outcome=failed_too_large", "outcome=blocked_hold",
                "outcome=cancelled", "outcome=noop", "outcome=failed");
        recorded.Where(entry => entry.Instrument == DataExportTelemetry.DurationHistogramName).Select(entry => entry.Value)
            .Should().Equal(2d, 1d, 0d, 0d, 0d, 0d);
        recorded.Where(entry => entry.Instrument == DataExportTelemetry.BundleBytesHistogramName)
            .Should().ContainSingle("a refused bundle stores nothing and records no size").Which.Value.Should().Be(4_321);
        recorded.Where(entry => entry.Instrument == DataExportTelemetry.TruncationCounterName)
            .Should().ContainSingle().Which.Value.Should().Be(2);
        recorded.Where(entry => entry.Instrument == DataExportTelemetry.PurgeCounterName).Select(entry => entry.Tags.Single())
            .Should().Equal("outcome=purged", "outcome=noop", "outcome=not_due", "outcome=failed");
        recorded.Where(entry => entry.Instrument is DataExportTelemetry.BundleBytesHistogramName or DataExportTelemetry.TruncationCounterName)
            .Should().OnlyContain(entry => entry.Tags.Length == 0, "the size and truncations carry no label at all");
        DataExportTelemetry.MeterName.Should().StartWith("learnstack.", "the host subscribes to learnstack.*");
    }

    /// <summary>
    /// The download counter's two labels are closed words, one per enumeration member and distinct; the service-level
    /// recording of each outcome is in <c>DataRequestServiceTests</c>, the one class that mints and reads chunks.
    /// </summary>
    [Fact]
    public void Each_download_operation_and_outcome_is_one_distinct_closed_label()
    {
        Enum.GetValues<DataExportDownloadOperation>().Select(DataExportTelemetry.Label).Should().Equal("mint", "chunk");
        Enum.GetValues<DataExportDownloadOutcome>().Select(DataExportTelemetry.Label)
            .Should().Equal("served", "refused", "limit", "custody_failed");
        Enum.GetValues<DataExportPurgeOutcome>().Select(DataExportTelemetry.Label)
            .Should().Equal("purged", "noop", "not_due", "failed");
        DataExportTelemetry.DownloadCounterName.Should().MatchRegex("^learnstack_data_export_[a-z_]+_total$");
    }

    private static List<string> Tags(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var labels = new List<string>();
        foreach (var tag in tags)
        {
            labels.Add(tag.Key + "=" + tag.Value);
        }

        return labels;
    }
}
