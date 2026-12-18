using System.Collections;
using System.Runtime.CompilerServices;
using System;
using Sandbox.Animation;

namespace Source1;

/// <summary>
/// A mounted model's animation skeleton and clips. The mount offers them as resources of their own,
/// named by the model's animation data; a clip is loaded the first time it is looked up.
/// </summary>
public sealed class ModelClips : IReadOnlyDictionary<string, Clip>
{
	static readonly ConditionalWeakTable<Model, ModelClips> Cache = new();
	static readonly ModelClips None = new( null );

	readonly SourceModelAnimationData _data;
	readonly HashSet<string> _names;
	readonly Dictionary<string, Clip> _loaded = new( StringComparer.OrdinalIgnoreCase );
	Skeleton _skeleton;
	bool _skeletonLoaded;
	Dictionary<string, Graph> _sequenceGraphs;
	List<PlaybackGraph> _playbackGraphs;

	sealed record PlaybackGraph( (string Name, bool Loop)[] Choices, Graph Graph );

	ModelClips( SourceModelAnimationData data )
	{
		_data = data;
		_names = new( data?.Clips ?? [], StringComparer.OrdinalIgnoreCase );
	}

	public static ModelClips Of( Model model ) => model is null ? None : Cache.GetValue( model, x => new ModelClips( x.GetData<SourceModelAnimationData>() ) );

	/// <summary>On the main thread, request background pose baking by sequence name or this model's .anim path.
	/// Await before loading the clips. Native clip creation still runs on the main thread.</summary>
	public Task PrefetchAsync( params string[] names )
	{
		ArgumentNullException.ThrowIfNull( names );
		if ( names.Length == 0 ) return Task.CompletedTask;
		if ( _data is null ) throw new InvalidOperationException( "The model has no mounted Source animations." );

		var folder = _data.ClipFolder;
		var prefix = $"{folder}/";
		var pending = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var name in names )
		{
			ArgumentException.ThrowIfNullOrWhiteSpace( name );
			var key = name.Replace( '\\', '/' );
			if ( key.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) ) key = key[prefix.Length..];
			if ( key.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) ) key = key[..^5];
			if ( !ContainsKey( key ) )
				throw new ArgumentException( $"Unknown animation '{name}' for {folder}.", nameof( names ) );
			if ( !IsLoaded( key ) ) pending.Add( key );
		}

		if ( pending.Count == 0 ) return Task.CompletedTask;
		var mount = Sandbox.Mounting.Directory.Get( MountContent.Of( folder ) ) as SourceGameMount;
		var source = mount?.BuiltAnimations( folder ) ?? throw new InvalidOperationException( $"Animations for {folder} are no longer mounted." );
		return source.Prefetch( pending.ToArray() );
	}

	internal string[] GroundBones => _data?.GroundBones ?? [];

	public Skeleton Skeleton
	{
		get
		{
			if ( _skeletonLoaded || string.IsNullOrEmpty( _data?.Skeleton ) ) return _skeleton;
			_skeletonLoaded = true;
			return _skeleton = Skeleton.Load( _data.Skeleton );
		}
	}

	Dictionary<(string, string), Clip> _layered;

	internal Clip OverPose( Model model, string stance, string sequence )
	{
		_layered ??= new();
		if ( _layered.TryGetValue( (stance, sequence), out var clip ) ) return clip;
		var mount = Sandbox.Mounting.Directory.Get( MountContent.Of( model ) ) as SourceGameMount;
		var source = mount?.BuiltAnimations( model.ResourcePath );
		var motion = this[sequence];
		if ( source?.BakeStack is null || !ContainsKey( stance ) ) return motion;
		var poses = source.BakeStack( [stance, sequence], [], motion.FrameCount );
		return _layered[(stance, sequence)] = ClipLoader.BuildClip( Skeleton, source, poses, motion.FrameRate, false );
	}

	internal Graph GetPlaybackGraph( (string Name, bool Loop)[] choices, Func<Graph> build )
	{
		_playbackGraphs ??= [];
		foreach ( var entry in _playbackGraphs )
			if ( choices.SequenceEqual( entry.Choices ) ) return entry.Graph;

		var graph = build();
		_playbackGraphs.Add( new( choices, graph ) );
		return graph;
	}

	internal Graph SequenceGraph( SourceModelSequenceData sequence )
	{
		if ( sequence is null || !TryGetValue( sequence.Name, out var clip ) || Skeleton is null ) return null;
		_sequenceGraphs ??= new( StringComparer.OrdinalIgnoreCase );
		if ( _sequenceGraphs.TryGetValue( sequence.Name, out var graph ) ) return graph;

		var builder = Graph.Builder;
		builder.WithSkeleton( Skeleton );
		var playback = builder.Clip( clip, new() { Looping = sequence.Looping, SampleRootMotion = false } );
		return _sequenceGraphs[sequence.Name] = builder.Create( playback, sequence.Name );
	}

	public bool TryGetValue( string key, out Clip value )
	{
		value = null;
		if ( key is null || !_names.Contains( key ) ) return false;
		if ( !_loaded.TryGetValue( key, out value ) )
		{
			value = Clip.Load( $"{_data.ClipFolder}/{key}.anim" );
			if ( value is null ) _names.Remove( key );
			else _loaded[key] = value;
		}

		return value is not null;
	}

	public Clip this[string key] => TryGetValue( key, out var clip ) ? clip : throw new KeyNotFoundException( $"The model has no animation clip '{key}'." );
	public bool ContainsKey( string key ) => key is not null && _names.Contains( key );
	internal bool IsLoaded( string key ) => _loaded.ContainsKey( key );
	public int Count => _names.Count;
	public IEnumerable<string> Keys => _names;
	public IEnumerable<Clip> Values => _names.ToArray().Select( name => TryGetValue( name, out var clip ) ? clip : null ).Where( clip => clip is not null );
	public IEnumerator<KeyValuePair<string, Clip>> GetEnumerator() => _names.ToArray()
		.Select( name => new KeyValuePair<string, Clip>( name, TryGetValue( name, out var clip ) ? clip : null ) ).Where( x => x.Value is not null ).GetEnumerator();
	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class ModelClipExtensions
{
	public static ModelClips AnimationClips( this Model model ) => ModelClips.Of( model );
	public static Skeleton AnimationSkeleton( this Model model ) => ModelClips.Of( model ).Skeleton;
}
