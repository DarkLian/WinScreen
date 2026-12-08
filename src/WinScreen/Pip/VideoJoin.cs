using Vortice.MediaFoundation;

namespace WinScreen.Pip;

// Video files of one view's replay (same size, rate and sound), one after another in a single file. Their pictures
// and sound are copied as they are, never encoded again, so it takes a moment however long they are.
internal static class VideoJoin
{
    internal static void Join(IReadOnlyList<string> parts, string path)
    {
        if (parts.Count == 0) throw new ArgumentException("Nothing to join.", nameof(parts));
        if (!VideoFileWriter.Supported) throw new InvalidOperationException("Media Foundation didn't start.");
        using IMFSinkWriter writer = MediaFactory.MFCreateSinkWriterFromURL(path, null, null);
        int video = -1, sound = -1;
        long offset = 0;
        foreach (string part in parts)
        {
            using IMFSourceReader reader = MediaFactory.MFCreateSourceReaderFromURL(part, null);
            (int Video, int Sound) streams = Streams(reader);
            if (video < 0)
            {
                using (IMFMediaType type = reader.GetNativeMediaType(streams.Video, 0))
                {
                    video = writer.AddStream(type);
                    writer.SetInputMediaType(video, type, null);
                }
                if (streams.Sound >= 0)
                    using (IMFMediaType type = reader.GetNativeMediaType(streams.Sound, 0))
                    {
                        sound = writer.AddStream(type);
                        writer.SetInputMediaType(sound, type, null);
                    }
                writer.BeginWriting();
            }
            reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
            reader.SetStreamSelection(streams.Video, true);
            bool withSound = sound >= 0 && streams.Sound >= 0;
            if (withSound) reader.SetStreamSelection(streams.Sound, true);
            int open = withSound ? 2 : 1;
            long end = offset;
            while (open > 0)
            {
                using IMFSample? sample = reader.ReadSample(SourceReaderIndex.AnyStream, SourceReaderControlFlag.None,
                    out int index, out SourceReaderFlag flags, out long time);
                if ((flags & SourceReaderFlag.Error) != 0) throw new InvalidOperationException("A part of the replay couldn't be read.");
                if (sample is not null && (index == streams.Video || index == streams.Sound && withSound))
                {
                    sample.SampleTime = time + offset;
                    // Compressed pictures carry their decoding time too, which the file is written by: it moves with them.
                    if (sample.GetUInt64(DecodeTime, out ulong decode).Success) sample.Set(DecodeTime, (ulong)((long)decode + offset));
                    end = Math.Max(end, time + offset + Math.Max(0, sample.SampleDuration));
                    writer.WriteSample(index == streams.Video ? video : sound, sample);
                }
                if ((flags & SourceReaderFlag.EndOfStream) != 0) open--;
            }
            offset = end;
        }
        writer.Finalize();
    }

    // The newest parts whose pictures match the newest one's (size, rate, encoding) and that have sound or not alike:
    // only those can be joined as they are.
    internal static IReadOnlyList<string> Joinable(IReadOnlyList<string> parts)
    {
        if (parts.Count == 0) return [];
        string? newest = Format(parts[^1]);
        if (newest is null) return [];
        int first = parts.Count - 1;
        while (first > 0 && Format(parts[first - 1]) == newest) first--;
        return [.. parts.Skip(first)];
    }

    private static string? Format(string part)
    {
        try
        {
            using IMFSourceReader reader = MediaFactory.MFCreateSourceReaderFromURL(part, null);
            (int video, int sound) = Streams(reader);
            using IMFMediaType type = reader.GetNativeMediaType(video, 0);
            byte[] header = type.GetBlobSize(MediaTypeAttributeKeys.MpegSequenceHeader, out uint size).Success && size > 0
                ? type.GetBlob(MediaTypeAttributeKeys.MpegSequenceHeader) : [];
            return $"{type.GetUInt64(MediaTypeAttributeKeys.FrameSize)} {type.GetUInt64(MediaTypeAttributeKeys.FrameRate)} {sound >= 0} {Convert.ToHexString(header)}";
        }
        catch (Exception unreadable) when (unreadable is SharpGen.Runtime.SharpGenException or InvalidOperationException)
        {
            Diagnostics.Log.Swallowed(unreadable);
            return null;
        }
    }

    private static readonly Guid DecodeTime = SampleAttributeKeys.DecodeTimestamp;

    // The first picture stream and the first sound stream (-1 when there is none).
    private static (int Video, int Sound) Streams(IMFSourceReader reader)
    {
        int video = -1, sound = -1;
        for (int index = 0; index < 8; index++)
        {
            IMFMediaType type;
            try { type = reader.GetCurrentMediaType(index); }
            catch (SharpGen.Runtime.SharpGenException) { break; }
            using (type)
            {
                Guid major = type.MajorType;
                if (major == MediaTypeGuids.Video && video < 0) video = index;
                else if (major == MediaTypeGuids.Audio && sound < 0) sound = index;
            }
        }
        if (video < 0) throw new InvalidOperationException("A part of the replay has no pictures.");
        return (video, sound);
    }
}
