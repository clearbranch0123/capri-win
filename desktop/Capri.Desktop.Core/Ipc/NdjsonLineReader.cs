using System.Text;

namespace Capri.Desktop.Core.Ipc;

public enum NdjsonReadStatus
{
    Line,
    EndOfStream,
    Oversized,
}

public readonly record struct NdjsonReadResult(NdjsonReadStatus Status, byte[]? LineBytes);

/// <summary>
/// Incremental bounded UTF-8 NDJSON line reader that enforces strict per-frame byte limits
/// before any string allocation occurs.
/// </summary>
public sealed class NdjsonLineReader
{
    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly byte[] _chunk = new byte[4096];
    private readonly MemoryStream _lineBuf = new(4096);
    private int _chunkOffset;
    private int _chunkCount;
    private bool _discardingOversized;

    public async Task<NdjsonReadResult> ReadLineBytesAsync(
        Stream stream,
        int maxLineBytes,
        CancellationToken ct = default)
    {
        while (true)
        {
            if (_chunkOffset >= _chunkCount)
            {
                _chunkOffset = 0;
                _chunkCount = await stream.ReadAsync(_chunk.AsMemory(0, _chunk.Length), ct).ConfigureAwait(false);
                if (_chunkCount == 0)
                {
                    if (_discardingOversized)
                    {
                        _discardingOversized = false;
                        _lineBuf.SetLength(0);
                        return new NdjsonReadResult(NdjsonReadStatus.Oversized, null);
                    }
                    if (_lineBuf.Length > 0)
                    {
                        var tail = _lineBuf.ToArray();
                        _lineBuf.SetLength(0);
                        if (tail.Length > maxLineBytes)
                        {
                            return new NdjsonReadResult(NdjsonReadStatus.Oversized, null);
                        }
                        return new NdjsonReadResult(NdjsonReadStatus.Line, tail);
                    }
                    return new NdjsonReadResult(NdjsonReadStatus.EndOfStream, null);
                }
            }

            int nlIdx = Array.IndexOf(_chunk, (byte)'\n', _chunkOffset, _chunkCount - _chunkOffset);
            if (nlIdx == -1)
            {
                int tailLen = _chunkCount - _chunkOffset;
                if (!_discardingOversized)
                {
                    if (_lineBuf.Length + tailLen > maxLineBytes)
                    {
                        _lineBuf.SetLength(0);
                        _discardingOversized = true;
                    }
                    else
                    {
                        _lineBuf.Write(_chunk, _chunkOffset, tailLen);
                    }
                }
                _chunkOffset = _chunkCount;
                continue;
            }

            int segLen = nlIdx - _chunkOffset;
            int prevOffset = _chunkOffset;
            _chunkOffset = nlIdx + 1;

            if (_discardingOversized)
            {
                _discardingOversized = false;
                _lineBuf.SetLength(0);
                return new NdjsonReadResult(NdjsonReadStatus.Oversized, null);
            }

            // Include +1 byte for '\n' in line limit check, matching Python/Rust protocol checks.
            if (_lineBuf.Length + segLen + 1 > maxLineBytes)
            {
                _lineBuf.SetLength(0);
                return new NdjsonReadResult(NdjsonReadStatus.Oversized, null);
            }

            _lineBuf.Write(_chunk, prevOffset, segLen);
            var line = _lineBuf.ToArray();
            _lineBuf.SetLength(0);
            return new NdjsonReadResult(NdjsonReadStatus.Line, line);
        }
    }
}
