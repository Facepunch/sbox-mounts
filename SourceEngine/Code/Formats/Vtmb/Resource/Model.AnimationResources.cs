using System;
using System.IO;
using Sandbox.Mounting;

namespace Source1.Vtmb;

/// <summary>
/// A character's animation skeleton and clips as resources of their own, below the model: <c>models/x.vmdl/skeleton.skel</c> and
/// <c>models/x.vmdl/&lt;clip&gt;.anim</c>, the clip names being <see cref="SourceAnimations.ClipPlan"/>'s. The game builds runtime
/// animation graphs over them, which is how a blend grid, a masked autolayer and an additive delta are composed the way retail's
/// pose builder composes them; the model's own baked sequences stay for direct playback.
/// </summary>
internal sealed class ModelAnimationResources
{
	public const string SkeletonName = "skeleton.skel";

	/// <summary>The bone mask a partial clip poses through, as the skeleton names it.</summary>
	public static string MaskName( string clip ) => $"mask_{clip}";

	private readonly MdlFile _target;
	private readonly SourceAnimations.ClipPlan _plan;
	private readonly Dictionary<string, (int Source, int Animation, bool Delta, bool Looping)> _clips = new( StringComparer.OrdinalIgnoreCase );

	public ModelAnimationResources( MdlFile target, IReadOnlyList<MdlFile> banks, Func<string, string, bool> keep )
	{
		_target = target;
		_plan = new SourceAnimations.ClipPlan( target, banks, keep );

		foreach ( var entry in _plan.Sequences )
		{
			var source = _plan.Sources[entry.Source];
			var sequence = source.GetSequence( entry.Sequence );
			_clips.TryAdd( entry.Label, (entry.Source, SourceAnimations.PlaybackAnimation( source, sequence ), (sequence.Flags & MdlFile.SequenceDelta) != 0, (sequence.Flags & MdlFile.SequenceLooping) != 0) );
		}

		foreach ( var entry in _plan.Cells )
		{
			var animation = _plan.Sources[entry.Source].GetAnimation( entry.Animation );
			_clips.TryAdd( entry.Name, (entry.Source, entry.Animation, entry.Delta, (animation.Flags & MdlFile.SequenceLooping) != 0) );
		}
	}

	public IEnumerable<string> ClipNames => _clips.Keys;

	public bool HasClip( string name ) => _clips.ContainsKey( name );

	private string BoneName( int bone )
	{
		var name = _target.GetBoneName( bone );
		return string.IsNullOrWhiteSpace( name ) ? $"_bone{bone}" : name;
	}

	/// <summary>
	/// The model's bones with their parent-relative bind, which is the rest every clip is baked against, and a mask per clip that
	/// poses only part of the body: weight 1 on the bones it animates, 0 elsewhere (retail's per-bone weight is binary).
	/// </summary>
	public Sandbox.Animation.Skeleton CreateSkeleton( string path )
	{
		var builder = Sandbox.Animation.Skeleton.Builder;
		var names = new string[_target.BoneCount];
		var byName = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < names.Length; i++ )
		{
			names[i] = BoneName( i );
			byName.TryAdd( names[i], i );
		}

		foreach ( var i in HierarchyOrder() )
		{
			var bone = _target.GetBone( i );
			builder.AddBone( names[i], new Transform( bone.Position, bone.Quaternion ), bone.Parent == -1 ? null : names[bone.Parent] );
		}

		foreach ( var (clip, (sourceIndex, animation, _, _)) in _clips )
		{
			var source = _plan.Sources[sourceIndex];
			if ( (uint)animation >= source.AnimationCount )
				continue;
			var mask = source.AnimationMask( animation );
			if ( Array.TrueForAll( mask, x => x ) )
				continue;

			var weights = new Dictionary<string, float>( StringComparer.OrdinalIgnoreCase );
			foreach ( var name in names )
				weights[name] = 0f;
			for ( var i = 0; i < mask.Length; i++ )
			{
				if ( mask[i] && byName.TryGetValue( source.GetBoneName( i ), out var target ) )
					weights[names[target]] = 1f;
			}
			if ( weights.Values.Any( x => x > 0f ) )
				builder.AddBoneMask( MaskName( clip ), weights );
		}

		return builder.Create( path );
	}

	/// <summary>
	/// One clip, every frame posed on the model's skeleton (the same bake the model's own sequences get). An additive clip is marked
	/// so and stores its scale as the difference from one, as the animation system takes it.
	/// </summary>
	public Sandbox.Animation.Clip CreateClip( string name, Sandbox.Animation.Skeleton skeleton, string path )
	{
		if ( !_clips.TryGetValue( name, out var entry ) || !skeleton.IsValid() )
			return null;

		var source = _plan.Sources[entry.Source];
		if ( (uint)entry.Animation >= source.AnimationCount )
			return null;

		MdlFile.AnimationTracks tracks;
		try
		{
			tracks = source.DecodeAnimation( entry.Animation );
		}
		catch ( InvalidDataException e )
		{
			Log.Trace( $"{path}: animation was not decoded: {e.Message}" );
			return null;
		}

		var animation = source.GetAnimation( entry.Animation );
		var fps = float.IsFinite( animation.Fps ) && animation.Fps > 0 ? animation.Fps : 30f;
		var clip = new SourceAnimations.Clip( name, fps, entry.Looping, entry.Delta, new SourceAnimations.TargetSkeleton( _target ),
			SourceAnimations.BoneMapFor( _target, source ), tracks );

		// The skeleton's bones are added parents first, which may not be the model's order.
		var order = HierarchyOrder();
		var skeletonIndex = new int[_target.BoneCount];
		var names = skeleton.Bones.Select( x => x.Name ).ToList();
		for ( var i = 0; i < skeletonIndex.Length; i++ )
			skeletonIndex[i] = names.FindIndex( x => string.Equals( x, BoneName( i ), StringComparison.OrdinalIgnoreCase ) );

		var builder = Sandbox.Animation.Clip.Builder;
		builder.Skeleton = skeleton;
		builder.FrameRate = fps;
		builder.IsAdditive = entry.Delta;
		var frame = new Transform[skeleton.BoneCount];
		var added = false;
		clip.Bake( pose =>
		{
			for ( var i = 0; i < frame.Length; i++ )
				frame[i] = entry.Delta ? Transform.Zero.WithScale( 0f ) : skeleton.Bones[i].LocalTransform;
			for ( var i = 0; i < pose.Length && i < skeletonIndex.Length; i++ )
			{
				var target = skeletonIndex[i];
				if ( target < 0 )
					continue;
				var local = pose[i];
				frame[target] = entry.Delta ? local.WithScale( local.Scale.x - 1f ) : local;
			}
			builder.AddFrame( frame );
			added = true;
		} );

		return added ? builder.Create( path ) : null;
	}

	private int[] _order;

	/// <summary>Bone indices with every parent ahead of its children.</summary>
	private int[] HierarchyOrder()
	{
		if ( _order is not null )
			return _order;
		var order = new List<int>( _target.BoneCount );
		var placed = new bool[_target.BoneCount];
		var chain = new Stack<int>();
		for ( var i = 0; i < _target.BoneCount; i++ )
		{
			for ( var current = i; current != -1 && !placed[current]; current = _target.GetBone( current ).Parent )
			{
				if ( chain.Count > _target.BoneCount )
					throw new InvalidDataException( "MDL bone hierarchy contains a cycle." );
				chain.Push( current );
			}
			while ( chain.TryPop( out var bone ) )
			{
				if ( placed[bone] )
					continue;
				placed[bone] = true;
				order.Add( bone );
			}
		}
		return _order = order.ToArray();
	}
}

internal sealed class ModelSkeletonLoader( string fullPath ) : ResourceLoader<Mount>
{
	protected override object Load() => Host.AnimationResources( fullPath )?.CreateSkeleton( Path );
}

internal sealed class ModelClipLoader( string fullPath, string name ) : ResourceLoader<Mount>
{
	protected override object Load()
	{
		var resources = Host.AnimationResources( fullPath );
		if ( resources is null || !resources.HasClip( name ) )
			return null;

		var skeleton = Sandbox.Animation.Skeleton.Load( $"{Parent.Path}/{ModelAnimationResources.SkeletonName}" );
		return resources.CreateClip( name, skeleton, Path );
	}
}

public sealed partial class Mount
{
	private readonly Dictionary<string, ModelAnimationResources> _animationResources = new( StringComparer.OrdinalIgnoreCase );

	internal ModelAnimationResources RememberAnimations( string path, MdlFile mdl, IReadOnlyList<MdlFile> banks )
	{
		lock ( _animationResources )
		{
			if ( !_animationResources.TryGetValue( path, out var resources ) || resources is null )
				_animationResources[path] = resources = new ModelAnimationResources( mdl, banks, null );
			return resources;
		}
	}

	/// <summary>A model's clip plan for its animation resources, made once; null when the model can't be read.</summary>
	internal ModelAnimationResources AnimationResources( string fullPath )
	{
		lock ( _animationResources )
		{
			if ( _animationResources.TryGetValue( fullPath, out var resources ) )
				return resources;
		}

		ModelAnimationResources created = null;
		try
		{
			var source = ReadVtmbModel( fullPath );
			created = new ModelAnimationResources( source.Source.Mdl, source.AnimationBanks, null );
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or ArgumentException )
		{
			Log.Trace( $"{fullPath}: animation resources unavailable: {e.Message}" );
		}

		lock ( _animationResources )
			return _animationResources.TryAdd( fullPath, created ) ? created : _animationResources[fullPath];
	}
}
