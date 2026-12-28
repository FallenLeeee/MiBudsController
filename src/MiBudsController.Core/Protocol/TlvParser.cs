namespace MiBudsController.Core.Protocol;

/// <summary>TLV 条目：Index 为协议索引号，Data 为对应字段数据。</summary>
public readonly record struct TlvEntry(byte Index, byte[] Data);

/// <summary>小米 RCSP TLV 流解析器。</summary>
public static class TlvParser
{
    /// <summary>
    /// 遍历小米 RCSP TLV 流。
    /// indexOffset=1 用于 [长度][索引][数据...]，
    /// indexOffset=2 用于 [长度][附加字节][索引][数据...] 的流。
    /// </summary>
    public static IReadOnlyList<TlvEntry> Walk(ReadOnlySpan<byte> payload, int indexOffset)
    {
        var entries = new List<TlvEntry>();
        int i = 0;

        // 每项结构：[长度][可选附加字节][索引][数据...]，长度含索引与数据（不含自身长度字节）。
        while (i + 1 < payload.Length)
        {
            // 长度须至少覆盖索引字节（+1 表示连个末端哨兵都没有），否则视为流结束。
            int length = payload[i];
            if (length <= indexOffset)
            {
                break;
            }

            // 索引字节位置越界则停止解析，避免越界读。
            int indexPosition = i + indexOffset;
            if (indexPosition >= payload.Length)
            {
                break;
            }

            // 数据区为索引之后的部分；不足一个完整项时停止。
            int dataStart = indexPosition + 1;
            int dataLength = length - indexOffset;
            if (dataStart + dataLength > payload.Length)
            {
                break;
            }

            entries.Add(new TlvEntry(payload[indexPosition], payload.Slice(dataStart, dataLength).ToArray()));
            // 跳至下一项：长度字节占 1 字节，其后共 length 字节。
            i += length + 1;
        }

        return entries;
    }
}
