using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using LearnStack.Modules.Identity.Application.Contracts.DataRequests;
using LearnStack.SharedKernel.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace LearnStack.Api.Identity;

/// <summary>Only the two batch actions get the 1.5 MiB envelope. Encode after the owner commits (ADR-0110).</summary>
internal sealed class DataExportChunkBatchResult(DataExportChunkBatchView batch) : IActionResult
{
    internal const int MaximumResponseBytes = 1536 * 1024;

    public async Task ExecuteResultAsync(ActionContext context)
    {
        ArrayBufferWriter<byte>? wire = null;
        try
        {
            ArgumentNullException.ThrowIfNull(context);
            const int size = DataRequestLimits.ChunkPlaintextBytes;
            if (batch.Count is < 1 or > DataRequestLimits.MaximumBatchChunks
                || batch.ChunkCount is < 1 or > DataRequestLimits.MaximumChunkCount
                || batch.StartIndex < 0 || batch.StartIndex > batch.ChunkCount - batch.Count
                || batch.Bytes.Length <= (batch.Count - 1) * size || batch.Bytes.Length > batch.Count * size
                || batch.StartIndex + batch.Count < batch.ChunkCount && batch.Bytes.Length != batch.Count * size)
                throw new InvalidOperationException("Invalid export batch.");

            wire = new ArrayBufferWriter<byte>(4 * ((batch.Bytes.Length + 2) / 3) + 512);
            using (var writer = new Utf8JsonWriter(wire))
            {
                writer.WriteStartObject();
                writer.WriteNumber("startIndex", batch.StartIndex);
                writer.WriteNumber("count", batch.Count);
                writer.WriteNumber("chunkCount", batch.ChunkCount);
                writer.WriteBase64String("bytes", batch.Bytes);
                writer.WriteEndObject();
            }

            if (wire.WrittenCount > MaximumResponseBytes)
                throw new InvalidOperationException("Export batch response exceeds its limit.");
            var response = context.HttpContext.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "application/json; charset=utf-8";
            response.Headers.CacheControl = "no-store";
            response.ContentLength = wire.WrittenCount;
            await response.Body.WriteAsync(wire.WrittenMemory, context.HttpContext.RequestAborted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(batch.Bytes);
            wire?.Clear();
        }
    }
}
