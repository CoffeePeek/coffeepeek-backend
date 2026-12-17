namespace CoffeePeek.MediaService.Services.CoffeeCutouts;

public sealed class CoffeeCutoutBuffer(int maxBytes) : MemoryStream
{
    private void Check(int count)
    {
        if (count < 0 || Position + count > maxBytes) throw new InvalidDataException("Coffee image exceeds byte limit.");
    }
    public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
    public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) { Check(count); return base.WriteAsync(buffer, offset, count, ct); }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { Check(buffer.Length); return base.WriteAsync(buffer, ct); }
}
