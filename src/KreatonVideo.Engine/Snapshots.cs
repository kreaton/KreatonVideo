using System.Text.Json;

namespace KreatonVideo.Engine;

/// <summary>
/// Makes copies of a project that are never changed, for the way back and for the threads that draw and play.
/// Clips that are the same as in the last copy are shared with it, so a copy costs little time and memory, however large the project is.
/// </summary>
public sealed class Snapshots
{
    /// <summary>What the clips and files of the project looked like in the last copy, and what stands for them there.</summary>
    Dictionary<object, (byte[] Content, object Copy)> _last = new(ReferenceEqualityComparer.Instance);

    /// <summary>Copies the project as it is now.</summary>
    public Project Take(Project project)
    {
        var now = new Dictionary<object, (byte[], object)>(ReferenceEqualityComparer.Instance);
        T Keep<T>(T item) where T : class
        {
            byte[] content = JsonSerializer.SerializeToUtf8Bytes(item);
            object copy = _last.TryGetValue(item, out var last) && last.Content.AsSpan().SequenceEqual(content) ? last.Copy : JsonSerializer.Deserialize<T>(content)!;
            now[item] = (content, copy);
            return (T)copy;
        }
        var result = project.With(Keep, Keep);
        _last = now;
        return result;
    }

    /// <summary>Makes a project that can be changed from a copy. The next copy shares with this one what stays the same.</summary>
    public Project Restore(Project snapshot)
    {
        var now = new Dictionary<object, (byte[], object)>(ReferenceEqualityComparer.Instance);
        T Renew<T>(T copy) where T : class
        {
            byte[] content = JsonSerializer.SerializeToUtf8Bytes(copy);
            var item = JsonSerializer.Deserialize<T>(content)!;
            now[item] = (content, copy);
            return item;
        }
        var result = snapshot.With(Renew, Renew);
        _last = now;
        return result;
    }
}
