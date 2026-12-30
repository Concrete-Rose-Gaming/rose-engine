using System.Numerics;
using Rose.Formats;

namespace Rose.Animation;

/// <summary>
/// Where every node of a model is right now: one translation, rotation and scale per node, starting from the
/// rest pose. Sample clips into it (and blend several), then the renderer turns it into bone matrices.
/// One pose can be drawn many times: a crowd marching in step needs one pose, not one per character.
/// </summary>
public sealed class ModelPose
{
    private readonly ModelFile _model;
    private readonly Vector3[] _translation;
    private readonly Quaternion[] _rotation;
    private readonly Vector3[] _scale;
    private readonly Matrix4x4[] _world;
    private bool _worldStale = true;

    /// <summary>Goes up every time the pose changes, so a renderer can tell a pose it has already turned into bones.</summary>
    public int Version { get; private set; }

    private void Changed()
    {
        _worldStale = true;
        Version++;
    }

    /// <summary>A pose for a model, which starts as the model rests.</summary>
    /// <param name="model">The model that it is for.</param>
    public ModelPose(ModelFile model)
    {
        _model = model ?? throw new ArgumentNullException(nameof(model));
        var n = model.Nodes.Count;
        _translation = new Vector3[n];
        _rotation = new Quaternion[n];
        _scale = new Vector3[n];
        _world = new Matrix4x4[n];
        Reset();
    }

    /// <summary>The model that this is a pose of.</summary>
    public ModelFile Model => _model;
    /// <summary>How many nodes the model has.</summary>
    public int NodeCount => _translation.Length;

    /// <summary>Back to the rest pose.</summary>
    public void Reset()
    {
        for (var i = 0; i < _translation.Length; i++)
        {
            var node = _model.Nodes[i];
            (_translation[i], _rotation[i], _scale[i]) = (node.Translation, node.Rotation, node.Scale);
        }
        Changed();
    }

    /// <summary>
    /// Put the clip at <paramref name="seconds"/> into the pose. Nodes the clip does not move keep what they had.
    /// With <paramref name="loop"/> time wraps around the clip; otherwise it holds the last frame.
    /// </summary>
    /// <param name="clip">A clip of this model, or one made for it with <see cref="ModelFile.Rebind"/>.</param>
    /// <param name="seconds">The time in the clip.</param>
    /// <param name="loop">Start again after the end.</param>
    public void Sample(ModelClip clip, float seconds, bool loop = true) => Blend(clip, seconds, 1f, loop);

    /// <summary>
    /// Move the pose towards the clip at <paramref name="seconds"/>: 0 changes nothing, 1 is the clip alone.
    /// Sample one clip and blend a second over it to fade between them.
    /// </summary>
    /// <param name="clip">A clip of this model, or one made for it with <see cref="ModelFile.Rebind"/>.</param>
    /// <param name="seconds">The time in the clip.</param>
    /// <param name="weight">How much of the clip there is in the result, from 0 to 1.</param>
    /// <param name="loop">Start again after the end.</param>
    public void Blend(ModelClip clip, float seconds, float weight, bool loop = true)
    {
        ArgumentNullException.ThrowIfNull(clip);
        if (weight <= 0f) return;
        weight = MathF.Min(weight, 1f);
        var t = ClipTime(clip, seconds, loop);
        foreach (var ch in clip.Channels)
        {
            if ((uint)ch.Node >= (uint)_translation.Length) continue;
            var (k, f) = Locate(ch.Times, t);
            if (ch.Interpolation == ModelInterpolation.Step) f = 0f;
            var v = ch.Values;
            switch (ch.Path)
            {
                case ModelChannelPath.Translation:
                    _translation[ch.Node] = Vector3.Lerp(_translation[ch.Node], Lerp3(v, k, f), weight);
                    break;
                case ModelChannelPath.Scale:
                    _scale[ch.Node] = Vector3.Lerp(_scale[ch.Node], Lerp3(v, k, f), weight);
                    break;
                default:
                    var a = new Quaternion(v[k * 4], v[k * 4 + 1], v[k * 4 + 2], v[k * 4 + 3]);
                    var next = Math.Min(k + 1, ch.Times.Length - 1);
                    var b = new Quaternion(v[next * 4], v[next * 4 + 1], v[next * 4 + 2], v[next * 4 + 3]);
                    var q = f > 0f ? Quaternion.Slerp(a, b, f) : a;
                    _rotation[ch.Node] = weight >= 1f ? Quaternion.Normalize(q) : Quaternion.Slerp(_rotation[ch.Node], q, weight);
                    break;
            }
        }
        Changed();
    }

    /// <summary>
    /// Move the pose towards another of the same model: 0 changes nothing, 1 is the other alone. With <paramref name="only"/>,
    /// one for each node, the rest of the nodes stay as they are: to wave with an arm while the legs walk.
    /// </summary>
    /// <param name="other">The pose to move towards. It is not changed.</param>
    /// <param name="weight">How much of it there is in the result, from 0 to 1.</param>
    /// <param name="only">For each node, whether it takes part. Leave it out for all.</param>
    public void Blend(ModelPose other, float weight, ReadOnlySpan<bool> only = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other._model != _model) throw new ArgumentException("The poses are of different models", nameof(other));
        if (!(weight > 0f)) return;
        weight = MathF.Min(weight, 1f);
        for (var i = 0; i < _translation.Length; i++)
        {
            if (!only.IsEmpty && !only[i]) continue;
            _translation[i] = Vector3.Lerp(_translation[i], other._translation[i], weight);
            _rotation[i] = Quaternion.Slerp(_rotation[i], other._rotation[i], weight);
            _scale[i] = Vector3.Lerp(_scale[i], other._scale[i], weight);
        }
        Changed();
    }

    /// <summary>The time inside the clip that <paramref name="seconds"/> lands on.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="seconds">The time since it started.</param>
    /// <param name="loop">Start again after the end.</param>
    public static float ClipTime(ModelClip clip, float seconds, bool loop)
    {
        if (clip.Duration <= 0f || float.IsNaN(seconds)) return 0f;
        if (!loop) return Math.Clamp(seconds, 0f, clip.Duration);
        var t = seconds % clip.Duration;
        return t < 0f ? t + clip.Duration : t;
    }

    private static Vector3 Lerp3(float[] v, int k, float f)
    {
        var a = new Vector3(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
        if (f <= 0f || (k + 1) * 3 >= v.Length) return a;
        return Vector3.Lerp(a, new Vector3(v[k * 3 + 3], v[k * 3 + 4], v[k * 3 + 5]), f);
    }

    /// <summary>The key at or before <paramref name="t"/> and how far towards the next key it is.</summary>
    private static (int Key, float Fraction) Locate(float[] times, float t)
    {
        if (times.Length == 1 || t <= times[0]) return (0, 0f);
        if (t >= times[^1]) return (times.Length - 1, 0f);
        int lo = 0, hi = times.Length - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) >> 1;
            if (times[mid] <= t) lo = mid; else hi = mid;
        }
        var span = times[hi] - times[lo];
        return (lo, span > 0f ? (t - times[lo]) / span : 0f);
    }

    /// <summary>Where a node is, from its parent.</summary>
    /// <param name="node">The number of the node, from <see cref="ModelFile.FindNode"/>.</param>
    public Vector3 GetTranslation(int node) => _translation[node];
    /// <summary>How a node is turned, from its parent.</summary>
    /// <param name="node">The number of the node, from <see cref="ModelFile.FindNode"/>.</param>
    public Quaternion GetRotation(int node) => _rotation[node];
    /// <summary>How big a node is, times its parent.</summary>
    /// <param name="node">The number of the node, from <see cref="ModelFile.FindNode"/>.</param>
    public Vector3 GetScale(int node) => _scale[node];

    /// <summary>Move one node by hand, after sampling (aim a head, bend a spine).</summary>
    /// <param name="node">The number of the node, from <see cref="ModelFile.FindNode"/>.</param>
    /// <param name="translation">Where it is, from its parent.</param>
    /// <param name="rotation">How it is turned, from its parent.</param>
    /// <param name="scale">How big it is, times its parent.</param>
    public void SetLocal(int node, Vector3 translation, Quaternion rotation, Vector3 scale)
    {
        (_translation[node], _rotation[node], _scale[node]) = (translation, rotation, scale);
        Changed();
    }

    /// <summary>Turn one node by hand, after sampling. What hangs on it turns along.</summary>
    /// <param name="node">The number of the node, from <see cref="ModelFile.FindNode"/>.</param>
    /// <param name="rotation">How it is turned, from its parent.</param>
    public void SetRotation(int node, Quaternion rotation)
    {
        _rotation[node] = rotation;
        Changed();
    }

    /// <summary>A node's place in the model's own space. Multiply by the model's world matrix to place things in hands.</summary>
    /// <param name="node">The number of the node, from <see cref="ModelFile.FindNode"/>.</param>
    public Matrix4x4 NodeMatrix(int node)
    {
        UpdateWorld();
        return _world[node];
    }

    private void UpdateWorld()
    {
        if (!_worldStale) return;
        for (var i = 0; i < _world.Length; i++)
        {
            var local = Matrix4x4.CreateScale(_scale[i]) * Matrix4x4.CreateFromQuaternion(_rotation[i]) * Matrix4x4.CreateTranslation(_translation[i]);
            var parent = _model.Nodes[i].Parent;
            _world[i] = parent >= 0 ? local * _world[parent] : local;
        }
        _worldStale = false;
    }

    /// <summary>The skinning matrix of one bone: from the bind pose to this pose.</summary>
    /// <param name="bone">The number of the bone in <see cref="ModelFile.Bones"/>.</param>
    public Matrix4x4 BoneMatrix(int bone)
    {
        UpdateWorld();
        var b = _model.Bones[bone];
        return b.InverseBind * _world[b.Node];
    }

    /// <summary>
    /// Write the bone matrices the way the GPU reads them: three Vector4 rows per bone (row r holds column r of
    /// the matrix, so a point p moves to (dot(row0, p), dot(row1, p), dot(row2, p))).
    /// </summary>
    /// <param name="destination">Where to write them. It needs room for three rows for each bone.</param>
    public void WritePalette(Span<Vector4> destination)
    {
        var bones = _model.Bones.Count;
        if (destination.Length < bones * 3) throw new ArgumentException($"Need room for {bones * 3} rows", nameof(destination));
        for (var i = 0; i < bones; i++)
        {
            var m = BoneMatrix(i);
            destination[i * 3] = new Vector4(m.M11, m.M21, m.M31, m.M41);
            destination[i * 3 + 1] = new Vector4(m.M12, m.M22, m.M32, m.M42);
            destination[i * 3 + 2] = new Vector4(m.M13, m.M23, m.M33, m.M43);
        }
    }
}
