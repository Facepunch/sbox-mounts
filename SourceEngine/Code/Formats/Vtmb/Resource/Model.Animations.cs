using System;
using System.IO;

namespace Source1.Vtmb;

internal sealed partial class SourceModelBuilder
{
	/// <summary>Clips posed at once. Bounds the frames held in memory while a batch is posed in parallel.</summary>
	private const int BakeBatch = 64;

	private void AddAnimations( ModelBuilder builder, MdlFile mdl, IReadOnlyList<MdlFile> banks )
	{
		// Posed a batch at a time, so a model never holds all its posed frames twice.
		var clips = SourceAnimations.Collect( mdl, banks, message => Log.Trace( $"{FullPath}: {message}" ) ).ToList();
		for ( var start = 0; start < clips.Count; start += BakeBatch )
		{
			foreach ( var clip in BakedClip.Bake( clips, start, Math.Min( BakeBatch, clips.Count - start ) ) )
				AddClip( builder, clip );
		}
	}

	/// <summary>
	/// A builder holding only the model's animations. Building one is plain managed work, so a worker can make it ahead
	/// of time and <see cref="BuildModel"/> adds the rest on the main thread.
	/// </summary>
	internal ModelBuilder BuildAnimations( MdlFile mdl, IReadOnlyList<MdlFile> banks )
	{
		var builder = Model.Builder;
		AddAnimations( builder, mdl, banks );
		return builder;
	}

	private static void AddClip( ModelBuilder builder, BakedClip clip )
	{
		var animation = builder.AddAnimation( clip.Name, clip.Fps )
			.WithLooping( clip.Looping )
			.WithDelta( clip.Delta );
		foreach ( var pose in clip.Frames )
			animation.AddFrame( pose );
	}
}

/// <summary>A clip posed on its model's skeleton, every frame, ready for the model builder.</summary>
internal sealed record BakedClip( string Name, float Fps, bool Looping, bool Delta, Transform[][] Frames )
{
	/// <summary>
	/// A character carries hundreds of bank sequences, and posing them was most of its build time. Each clip poses
	/// independently and returned in their original order.
	/// </summary>
	public static BakedClip[] Bake( IReadOnlyList<SourceAnimations.Clip> clips, int start, int count )
	{
		var baked = new BakedClip[count];
		for ( var i = 0; i < count; i++ )
		{
			var clip = clips[start + i];
			var frames = new Transform[clip.FrameCount][];
			var frame = 0;
			clip.Bake( pose => frames[frame++] = pose.ToArray() );
			baked[i] = new BakedClip( clip.Name, clip.Fps, clip.Looping, clip.Delta, frames );
		}
		return baked;
	}
}

/// <summary>
/// Turns a model's sequences, and those of its <c>$includemodel</c> banks, into clips posed on the
/// model's own skeleton.
/// </summary>
internal static class SourceAnimations
{
	private const float DefaultFps = 30f;

	/// <summary>Receives one frame of parent-relative poses in target bone order. The span is reused after the call returns.</summary>
	internal delegate void PoseSink( Span<Transform> pose );

	/// <summary>
	/// One sequence's base clip. It holds the decoded tracks of its source model and poses them on the
	/// target skeleton only when baked, so a clip never holds a full-skeleton copy of its frames.
	/// </summary>
	internal sealed class Clip
	{
		private readonly TargetSkeleton _target;
		private readonly MdlFile.AnimationTracks _tracks;
		private readonly int[] _sourceBones;
		private readonly int[] _targetBones;
		private readonly int[] _varyingBones;

		internal Clip( string name, float fps, bool looping, bool delta, TargetSkeleton target, int[] map, MdlFile.AnimationTracks tracks )
		{
			Name = name;
			Fps = fps;
			Looping = looping;
			Delta = delta;
			_target = target;
			_tracks = tracks;

			// Later source bones win when two share a target bone, as with a plain per-bone overwrite.
			var sourceBones = new List<int>( map.Length );
			for ( var i = 0; i < map.Length; i++ )
			{
				if ( map[i] >= 0 && tracks.IsAnimated( i ) )
					sourceBones.Add( i );
			}
			_sourceBones = sourceBones.ToArray();
			_targetBones = Array.ConvertAll( _sourceBones, i => map[i] );

			// Every other bone holds its rest pose on every frame, which never needs a hemisphere flip.
			var varying = new bool[target.BoneCount];
			foreach ( var bone in _targetBones )
				varying[bone] = true;
			if ( !delta )
			{
				foreach ( var bone in target.SplitBones )
					varying[bone] = true;
			}
			_varyingBones = Array.FindAll( Enumerable.Range( 0, target.BoneCount ).ToArray(), i => varying[i] );
		}

		public string Name { get; }
		public float Fps { get; }
		public bool Looping { get; }
		public bool Delta { get; }
		public int FrameCount => _tracks.FrameCount;

		/// <summary>Poses each frame on the target skeleton and hands it to <paramref name="sink"/>, in order.</summary>
		public void Bake( PoseSink sink )
		{
			var boneCount = _target.BoneCount;
			var previous = new Transform[boneCount];
			var current = new Transform[boneCount];
			var model = new Rotation[boneCount];
			var rest = Delta ? _target.Identity : _target.Bind;
			for ( var frame = 0; frame < FrameCount; frame++ )
			{
				rest.CopyTo( current );
				_tracks.GetPoses( frame, _sourceBones, _targetBones, current );
				if ( !Delta )
					_target.ApplySplitInheritance( current, model );
				if ( frame > 0 )
					AlignHemispheres( previous, current, _varyingBones );
				sink( current );
				(previous, current) = (current, previous);
			}
		}
	}

	/// <summary>The animation clips to bake, taking the first claim to each label in include order.</summary>
	internal sealed class ClipPlan
	{
		/// <summary>A sequence taken by its label: its base cell, baked under the label.</summary>
		public readonly record struct SequenceEntry( int Source, int Sequence, string Label );

		/// <summary>An animation taken under its own name: a blend grid's cell, or one of the shared directional move cells.</summary>
		public readonly record struct CellEntry( int Source, int Animation, string Name, bool Delta );

		public List<SequenceEntry> Sequences { get; } = [];
		public List<CellEntry> Cells { get; } = [];

		private readonly Dictionary<(int Source, int Animation), string> CellNames = [];

		public IReadOnlyList<MdlFile> Sources { get; }

		public ClipPlan( MdlFile target, IReadOnlyList<MdlFile> banks, Func<string, string, bool> keep )
		{
			var sources = new List<MdlFile> { target };
			sources.AddRange( banks );
			Sources = sources;

			var claimed = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			for ( var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++ )
			{
				var source = sources[sourceIndex];
				if ( sourceIndex > 0 && !SharesBones( target, source ) )
					continue;

				// A label claimed earlier shadows this source's own; a label left out stays claimed, so a later bank's clip of the same
				// name doesn't take its place.
				var taken = new List<int>();
				var owned = new bool[source.SequenceCount];
				for ( var i = 0; i < source.SequenceCount; i++ )
				{
					var sequence = source.GetSequence( i );
					if ( string.IsNullOrWhiteSpace( sequence.Label ) || !claimed.Add( sequence.Label ) )
						continue;
					owned[i] = true;
					if ( keep is null || sourceIndex == 0 || keep( sequence.Label, sequence.Activity ) )
						taken.Add( i );
				}

				// A kept sequence's autolayers come with it: they are what pose the weapon over a gait or a stance. Never recursive on
				// shipped content, so one pass covers it.
				// An attack's chain successor comes with it too, and the successor's own, as far as the chain runs; a successor is a label in
				// the same bank (LookupSequence, case-insensitive), and some carry no activity the filter would keep.
				var takenSet = new HashSet<int>( taken );
				var byLabel = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
				for ( var i = 0; i < source.SequenceCount; i++ )
				{
					if ( owned[i] )
						byLabel.TryAdd( source.GetSequence( i ).Label, i );
				}
				for ( var n = 0; n < taken.Count; n++ )
				{
					if ( source.GetSequence( taken[n] ).Chain is { } chain && byLabel.TryGetValue( chain, out var next ) && takenSet.Add( next ) )
						taken.Add( next );
				}
				foreach ( var i in taken.ToArray() )
				{
					foreach ( var layer in source.GetSequence( i ).Blend?.AutoLayers ?? [] )
					{
						if ( owned[layer] && takenSet.Add( layer ) )
							taken.Add( layer );
					}
				}

				taken.Sort();
				foreach ( var i in taken )
				{
					var sequence = source.GetSequence( i );
					if ( (uint)sequence.Animation >= source.AnimationCount )
						continue;
					Sequences.Add( new SequenceEntry( sourceIndex, i, sequence.Label ) );
				}

				// Every cell of a kept blend grid, under its own animation name; a name another source's clip already holds gets that
				// source's index after an '@', so a grid always names the cells it really blends.
				foreach ( var i in taken )
				{
					var sequence = source.GetSequence( i );
					if ( sequence.Blend is not { Cells.Length: > 1 } blend )
						continue;
					var delta = (sequence.Flags & MdlFile.SequenceDelta) != 0;
					foreach ( var cell in blend.Cells )
						AddCell( claimed, sourceIndex, source, cell, delta );
				}

				// The shared directional move cells keep their plain names for the game's own gait code, whether or not a kept grid
				// named them.
				for ( var animation = 0; animation < source.AnimationCount; animation++ )
				{
					var name = source.GetAnimation( animation ).Name;
					if ( !IsDirectionalMoveClip( name ) || CellNames.ContainsKey( (sourceIndex, animation) ) || claimed.Contains( name ) )
						continue;
					if ( keep is not null && sourceIndex > 0 && !keep( name, null ) )
					{
						claimed.Add( name );
						continue;
					}
					AddCell( claimed, sourceIndex, source, animation, false );
				}
			}
		}

		private void AddCell( HashSet<string> claimed, int sourceIndex, MdlFile source, int animation, bool delta )
		{
			if ( CellNames.ContainsKey( (sourceIndex, animation) ) )
				return;
			var name = source.GetAnimation( animation ).Name;
			if ( string.IsNullOrWhiteSpace( name ) || !claimed.Add( name ) )
			{
				name = $"{name}@{sourceIndex}";
				if ( !claimed.Add( name ) )
					return;
			}
			CellNames[(sourceIndex, animation)] = name;
			Cells.Add( new CellEntry( sourceIndex, animation, name, delta ) );
		}

		private static bool SharesBones( MdlFile target, MdlFile source )
		{
			var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
			for ( var i = 0; i < target.BoneCount; i++ )
				names.Add( target.GetBoneName( i ) );
			for ( var i = 0; i < source.BoneCount; i++ )
			{
				if ( names.Contains( source.GetBoneName( i ) ) )
					return true;
			}
			return false;
		}
	}

	internal static SourceModelSequenceData[] StoredSequences( MdlFile target, IReadOnlyList<MdlFile> banks )
	{
		var plan = new ClipPlan( target, banks, null );
		return plan.Sequences.Select( entry =>
		{
			var source = plan.Sources[entry.Source];
			var sequence = source.GetSequence( entry.Sequence );
			var activity = sequence.Activity switch
			{
				"ACT_MELEE_ATTACK_FISTS" when entry.Source == 0 => "ACT_MELEE_ATTACK1",
				"ACT_MELEE_ATTACK" when !entry.Label.StartsWith( "Jump", StringComparison.OrdinalIgnoreCase )
					&& !entry.Label.StartsWith( "Rocket", StringComparison.OrdinalIgnoreCase )
					&& !entry.Label.StartsWith( "role_", StringComparison.OrdinalIgnoreCase ) => "ACT_MELEE_ATTACK1",
				"ACT_WALK" when entry.Label.Equals( "run", StringComparison.OrdinalIgnoreCase ) => "ACT_RUN",
				"ACT_TZ_WALK2" when entry.Label.Equals( "walk", StringComparison.OrdinalIgnoreCase ) => "ACT_WALK",
				_ => sequence.Activity
			};
			return new SourceModelSequenceData
			{
				Name = entry.Label,
				Activity = activity,
				ActivityWeight = sequence.Weight,
				Looping = (sequence.Flags & MdlFile.SequenceLooping) != 0,
				Delta = (sequence.Flags & MdlFile.SequenceDelta) != 0,
				Snap = (sequence.Flags & MdlFile.SequenceNoTransition) != 0,
				FadeIn = sequence.Blend?.Fade ?? 0,
				FadeOut = sequence.Blend?.Fade ?? 0,
				GroundSpeed = source.GetAnimation( PlaybackAnimation( source, sequence ) ).GroundSpeed,
				Events = (sequence.Events ?? []).Select( e => new SourceModelSequenceData.Event
				{
					Cycle = e.Cycle, Id = e.Event, Type = e.Type, Options = e.Options
				} ).ToArray()
			};
		} ).ToArray();
	}

	/// <summary>
	/// Every clip the model carries, posed on its own skeleton: each kept sequence's base cell under its label, then every cell of
	/// a kept blend grid under its animation name (<see cref="ClipPlan"/>). Bank bones are matched to the model by name; bones a
	/// clip does not animate hold the model's bind pose, or identity in an additive clip. Clips that cannot be decoded are
	/// reported and skipped.
	/// </summary>
	// keep: which bank clips to take; null takes all. The model's own sequences are always taken.
	internal static IEnumerable<Clip> Collect( MdlFile target, IReadOnlyList<MdlFile> banks, Action<string> warn, Func<string, string, bool> keep = null )
	{
		if ( target.BoneCount == 0 )
			yield break;

		var plan = new ClipPlan( target, banks, keep );
		var skeleton = new TargetSkeleton( target );
		var maps = new Dictionary<int, int[]>();

		int[] MapFor( int sourceIndex )
		{
			if ( !maps.TryGetValue( sourceIndex, out var map ) )
				maps[sourceIndex] = map = BoneMapFor( target, plan.Sources[sourceIndex] );
			return map;
		}

		foreach ( var entry in plan.Sequences )
		{
			var source = plan.Sources[entry.Source];
			var sequence = source.GetSequence( entry.Sequence );
			if ( TryDecode( source, sequence.Animation, $"sequence '{sequence.Label}'", warn ) is not { } tracks )
				continue;
			yield return new Clip( sequence.Label, ClipFps( source.GetAnimation( sequence.Animation ) ), (sequence.Flags & MdlFile.SequenceLooping) != 0,
				(sequence.Flags & MdlFile.SequenceDelta) != 0, skeleton, MapFor( entry.Source ), tracks );
		}

		foreach ( var entry in plan.Cells )
		{
			var source = plan.Sources[entry.Source];
			if ( TryDecode( source, entry.Animation, $"animation '{entry.Name}'", warn ) is not { } tracks )
				continue;
			var animation = source.GetAnimation( entry.Animation );
			yield return new Clip( entry.Name, ClipFps( animation ), (animation.Flags & MdlFile.SequenceLooping) != 0 || IsDirectionalMoveClip( animation.Name ),
				entry.Delta, skeleton, MapFor( entry.Source ), tracks );
		}
	}

	// The first cell of a Bloodlines biped gait walks backward. The Source NPC graph plays the forward cell.
	internal static int PlaybackAnimation( MdlFile source, MdlFile.StudioSequence sequence )
	{
		if ( sequence.Activity is "ACT_WALK" or "ACT_RUN" && sequence.Blend is { Cells.Length: > 1 } blend )
		{
			foreach ( var cell in blend.Cells )
			{
				var name = source.GetAnimation( cell ).Name;
				if ( IsDirectionalMoveClip( name ) && name.EndsWith( "_0", StringComparison.Ordinal ) )
					return cell;
			}
		}
		return sequence.Animation;
	}

	private static float ClipFps( MdlFile.StudioAnimation animation ) =>
		float.IsFinite( animation.Fps ) && animation.Fps > 0 ? animation.Fps : DefaultFps;

	private static MdlFile.AnimationTracks TryDecode( MdlFile source, int animation, string what, Action<string> warn )
	{
		if ( (uint)animation >= source.AnimationCount )
		{
			warn( $"{what} references missing animation {animation}." );
			return null;
		}
		try
		{
			return source.DecodeAnimation( animation );
		}
		catch ( InvalidDataException e )
		{
			warn( $"{what} was not imported: {e.Message}" );
			return null;
		}
	}

	/// <summary>Each source bone's target bone by name, -1 for none; the model's own bones map to themselves.</summary>
	internal static int[] BoneMapFor( MdlFile target, MdlFile source )
	{
		var map = new int[source.BoneCount];
		if ( source == target )
		{
			for ( var i = 0; i < map.Length; i++ )
				map[i] = i;
			return map;
		}
		var targetBones = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < target.BoneCount; i++ )
			targetBones.TryAdd( target.GetBoneName( i ), i );
		for ( var i = 0; i < map.Length; i++ )
			map[i] = targetBones.GetValueOrDefault( source.GetBoneName( i ), -1 );
		return map;
	}

	/// <summary>
	/// One of the shared move_yaw blend grid's own cells: <c>walk_0</c>, <c>run_225</c>, <c>sneak_315</c>, and so on, and the NPC
	/// run's own <c>npc_run_*</c> cells, which the plain <c>run</c> and every firearm's run blend (melee runs blend <c>run_*</c>).
	/// </summary>
	private static readonly System.Text.RegularExpressions.Regex DirectionalMoveClip = new(
		@"^(?:npc_run|walk|run|sneak)_(?:0|45|90|135|180|225|270|315)$",
		System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled );

	private static bool IsDirectionalMoveClip( string label ) => !string.IsNullOrEmpty( label ) && DirectionalMoveClip.IsMatch( label );

	/// <summary>Keeps each bone's quaternion on the same side as the previous frame so interpolation takes the short arc.</summary>
	private static void AlignHemispheres( ReadOnlySpan<Transform> previous, Span<Transform> current, ReadOnlySpan<int> bones )
	{
		foreach ( var i in bones )
		{
			var a = previous[i].Rotation;
			var b = current[i].Rotation;
			if ( a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w < 0 )
				current[i] = current[i].WithRotation( new Rotation( -b.x, -b.y, -b.z, -b.w ) );
		}
	}

	/// <summary>The target model's rest rows and the bones its split-inheritance rule touches, shared by its clips.</summary>
	internal sealed class TargetSkeleton
	{
		private readonly int[] _parents;
		private readonly bool[] _split;
		private readonly int[] _modelBones;
		private readonly int[] _splitBones;

		public TargetSkeleton( MdlFile mdl )
		{
			BoneCount = mdl.BoneCount;
			Bind = new Transform[BoneCount];
			Identity = new Transform[BoneCount];
			_parents = new int[BoneCount];
			_split = new bool[BoneCount];
			for ( var i = 0; i < BoneCount; i++ )
			{
				var bone = mdl.GetBone( i );
				Bind[i] = new Transform( bone.Position, bone.Quaternion );
				Identity[i] = Transform.Zero;
				_parents[i] = bone.Parent;
				_split[i] = (bone.Flags & MdlFile.BoneSplitInheritance) != 0;
			}

			// A root's rotation is already entity-rooted. Only a split bone's ancestors need their model-space rotation.
			_splitBones = Array.FindAll( Enumerable.Range( 0, BoneCount ).ToArray(), i => _split[i] && _parents[i] != -1 );
			var needed = new bool[BoneCount];
			foreach ( var i in _splitBones )
			{
				needed[i] = true;
				for ( var parent = _parents[i]; parent != -1 && !needed[parent]; parent = _parents[parent] )
					needed[parent] = true;
			}
			_modelBones = Array.FindAll( GetHierarchyOrder( mdl ), i => needed[i] );
		}

		public int BoneCount { get; }

		/// <summary>The bones <see cref="ApplySplitInheritance"/> rewrites.</summary>
		public ReadOnlySpan<int> SplitBones => _splitBones;

		/// <summary>The bind pose, the rest of a clip's unanimated bones.</summary>
		public Transform[] Bind { get; }

		/// <summary>The identity pose, the rest of an additive clip's unanimated bones.</summary>
		public Transform[] Identity { get; }

		/// <summary>
		/// Bloodlines roots the rotation of a <see cref="MdlFile.BoneSplitInheritance"/> bone (the biped's
		/// <c>Bip01 Spine1</c>) in the entity rather than its parent, while its position still follows the parent.
		/// The engine's hierarchy always inherits rotation, so the clip's local rotation is re-expressed against
		/// the parent's posed model-space rotation. <paramref name="model"/> is scratch space, one entry per bone.
		/// </summary>
		public void ApplySplitInheritance( Span<Transform> pose, Span<Rotation> model )
		{
			foreach ( var i in _modelBones )
			{
				var parent = _parents[i];
				if ( parent == -1 )
				{
					model[i] = pose[i].Rotation;
					continue;
				}
				if ( _split[i] )
				{
					model[i] = pose[i].Rotation;
					pose[i] = pose[i].WithRotation( model[parent].Inverse * model[i] );
					continue;
				}
				model[i] = model[parent] * pose[i].Rotation;
			}
		}

		/// <summary>Bone indices ordered so that every parent precedes its children.</summary>
		private static int[] GetHierarchyOrder( MdlFile mdl )
		{
			var order = new List<int>( mdl.BoneCount );
			var placed = new bool[mdl.BoneCount];
			var chain = new Stack<int>();
			for ( var i = 0; i < mdl.BoneCount; i++ )
			{
				for ( var current = i; current != -1 && !placed[current]; current = mdl.GetBone( current ).Parent )
				{
					if ( chain.Count > mdl.BoneCount )
						throw new InvalidDataException( "MDL bone hierarchy contains a cycle." );
					chain.Push( current );
				}
				while ( chain.TryPop( out var bone ) )
				{
					placed[bone] = true;
					order.Add( bone );
				}
			}
			return order.ToArray();
		}
	}
}
