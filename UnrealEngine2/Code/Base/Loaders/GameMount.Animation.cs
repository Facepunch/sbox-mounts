using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

public abstract partial class GameMount
{
	private protected virtual void AddBoneMasks( SkeletonBuilder builder, Model model ) { }

	readonly record struct MeshSpace( Vector3 Origin, Vector3 Scale, Rotation Basis, float UnitsToInches )
	{
		public bool Uniform => Scale.x == Scale.y && Scale.y == Scale.z;

		// UE2 scales the posed mesh. A child bone's local X can point straight up in mesh space.
		public static Vector3 ScaleOffset( Vector3 offset, Rotation parent, Vector3 scale ) =>
			parent.Inverse * ((parent * offset) * scale);

		public Transform BoneTransform( Vector3 position, Rotation rotation, bool root )
		{
			var q = root ? rotation : rotation.Conjugate;
			var orientation = new Rotation( -q.x, q.y, -q.z, q.w );
			if ( root ) position -= Origin;
			if ( root || Uniform ) position *= Scale;
			var translation = ToEngine( position ) * UnitsToInches;
			return root ? new( Basis * translation, Basis * orientation ) : new( translation, orientation );
		}
	}

	sealed class AnimationSet( string path, UnrealPackage package, UnrealPackage.Export export )
	{
		UnrealAnimation directory;

		int FindSequence( string name )
		{
			var sequences = directory.Sequences;
			for ( int i = 0; i < sequences.Length; i++ )
				if ( sequences[i].Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) return i;
			return -1;
		}

		public bool Contains( BaseFileSystem files, string name )
		{
			if ( directory is null )
			{
				using var stream = files.OpenRead( path );
				directory = UnrealAnimation.Read( stream, package, export );
			}
			return FindSequence( name ) >= 0;
		}

		/// <summary>How long a sequence plays, in seconds (0 if there is no such sequence).</summary>
		public float Length( BaseFileSystem files, string name )
		{
			if ( !Contains( files, name ) ) return 0;
			var sequence = directory.Sequences[FindSequence( name )];
			return sequence.Rate > 0 ? sequence.Frames / sequence.Rate : 0;
		}

		public Clip Load( GameMount host, string sequenceName, string clipPath, Skeleton skeleton, MeshSpace space )
		{
			using var stream = host.files.OpenRead( path );
			directory ??= UnrealAnimation.Read( stream, package, export );
			int index = FindSequence( sequenceName );
			if ( index < 0 ) return null;
			var sequence = directory.Sequences[index];
			var motion = directory.ReadMotion( stream, package, index );
			var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = sequence.Rate };
			var bones = skeleton.Bones;
			var tracks = new UnrealAnimation.Track[bones.Count];
			var boneIds = new Dictionary<string, int>( bones.Count, StringComparer.OrdinalIgnoreCase );
			var frame = new Transform[bones.Count];
			foreach ( var bone in bones )
			{
				boneIds.Add( bone.Name, bone.Index );
				frame[bone.Index] = bone.LocalTransform;
			}
			for ( int i = 0; i < motion.Tracks.Length; i++ )
			{
				int source = motion.BoneIndices.Length == 0 ? i : motion.BoneIndices[i];
				if ( (uint)source < directory.Bones.Length && boneIds.TryGetValue( directory.Bones[source].Name, out int bone ) )
					tracks[bone] = motion.Tracks[i];
			}
			var posed = space.Uniform ? frame : new Transform[bones.Count];
			var rotations = space.Uniform ? null : new Rotation[bones.Count];
			// Untracked bones start in the scaled bind pose. Recover their local offsets before sampling.
			if ( rotations is not null && Array.IndexOf( tracks, null ) >= 0 )
				ScaleOffsets( frame, frame, Vector3.One / space.Scale );
			var keys = new int[tracks.Length];
			for ( int f = 0; f < sequence.Frames; f++ )
			{
				for ( int b = 0; b < tracks.Length; b++ )
				{
					if ( tracks[b] is not { } track ) continue;
					if ( f > 0 && track.Times.Length == 1 ) continue;
					var times = track.Times;
					int key = keys[b];
					while ( key + 1 < times.Length && times[key + 1] <= f ) key++;
					keys[b] = key;
					int next = Math.Min( key + 1, times.Length - 1 );
					float t = next == key ? 0 : (f - times[key]) / (times[next] - times[key]);
					var position = track.Positions.Length == 1 ? track.Positions[0] : Vector3.Lerp( track.Positions[key], track.Positions[next], t );
					var rotation = t == 0 ? track.Rotations[key] : Rotation.Slerp( track.Rotations[key], track.Rotations[next], t );
					frame[b] = space.BoneTransform( position, rotation, bones[b].ParentIndex < 0 );
				}
				if ( rotations is not null ) ScaleOffsets( frame, posed, space.Scale );
				builder.AddFrame( posed );
			}
			if ( sequence.Frames == 1 ) builder.AddFrame( posed );
			var owner = System.IO.Path.GetFileNameWithoutExtension( path );
			foreach ( var notify in sequence.Notifies )
			{
				AnimationEvent payload = null;
				if ( notify.Object != 0 && host.TryResolve( host.notifies, package, package.ObjectPath( notify.Object, owner ), out var source ) )
					payload = source.Load( host, notify.Object > 0 ? stream : null );
				if ( payload is null && notify.Function != "None" ) payload = new AnimationNotify { Name = notify.Function };
				if ( payload is null ) continue;
				// UE2 divides event frame numbers by the frame count. Clip time ends at the last frame.
				float time = sequence.Frames > 1 ? notify.Time * sequence.Frames / (sequence.Frames - 1) : notify.Time;
				builder.AddEvent( Math.Min( time, 1f ), payload );
			}
			return builder.Create( clipPath );

			void ScaleOffsets( Transform[] source, Transform[] target, Vector3 scale )
			{
				for ( int i = 0; i < source.Length; i++ )
				{
					var local = source[i];
					int parent = bones[i].ParentIndex;
					if ( parent < 0 ) rotations[i] = space.Basis.Inverse * local.Rotation;
					else
					{
						local.Position = MeshSpace.ScaleOffset( local.Position, rotations[parent], scale );
						rotations[i] = rotations[parent] * local.Rotation;
					}
					target[i] = local;
				}
			}
		}
	}

	internal bool HasSequence( string model, string name, string set = null ) =>
		GetByPath( model ) is SkeletalModel source && source.HasSequence( name, set );

	/// <summary>How long a model's sequence plays, in seconds (0 if it has no such sequence).</summary>
	internal float SequenceLength( string model, string name ) =>
		GetByPath( model ) is SkeletalModel source ? source.SequenceLength( name ) : 0;

	sealed partial class SkeletalModel
	{
		public bool HasSequence( string name, string set )
		{
			EnsureHeader();
			var source = animation;
			if ( set is not null && !Host.TryResolve( Host.animations, package, set, out source ) ) return false;
			return source?.Contains( Host.files, name ) == true;
		}

		public float SequenceLength( string name )
		{
			EnsureHeader();
			return animation?.Length( Host.files, name ) ?? 0;
		}
		MeshSpace space;
		AnimationSet animation;
		const string SkeletonName = "skeleton.skel";

		protected override ResourceLoader ResolveChild( string name, out ResourceType type )
		{
			type = default;
			if ( SplitBone is not null && (name == "upper.vmdl" || name == "lower.vmdl") )
			{
				type = ResourceType.Model;
				return new BodyHalf( name == "upper.vmdl" );
			}
			if ( name.Equals( SkeletonName, StringComparison.OrdinalIgnoreCase ) )
			{
				type = ResourceType.AnimationSkeleton;
				return new AnimationResource();
			}
			if ( name.EndsWith( ".ag", StringComparison.OrdinalIgnoreCase ) && HasSequence( name[..^3], null ) )
			{
				type = ResourceType.AnimationGraph;
				return new LoopingClipGraph( null, name[..^3] );
			}
			if ( !name.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) ) return null;
			type = ResourceType.AnimationClip;
			// A qualified clip uses a linked MeshAnimation on this mesh's skeleton.
			int separator = name.LastIndexOf( '/' );
			if ( separator < 0 ) return new AnimationResource( name[..^5] );
			return Host.TryResolve( Host.animations, package, name[..separator], out var set )
				? new AnimationResource( name[(separator + 1)..^5], set ) : null;
		}

		sealed class BodyHalf( bool upper ) : ResourceLoader<GameMount>
		{
			protected override object Load() => ((SkeletalModel)Parent).Build( Path, upperHalf: upper );
		}

		sealed class AnimationResource( string sequence = null, AnimationSet set = null ) : ResourceLoader<GameMount>
		{
			protected override object Load()
			{
				var parent = (SkeletalModel)Parent;
				if ( Model.Load( parent.Path ) is not { IsError: false } model ) return null;
				if ( sequence is not null )
				{
					var skeleton = Skeleton.Load( $"{parent.Path}/{SkeletonName}" );
					parent.EnsureHeader();
					return (set ?? parent.animation)?.Load( Host, sequence, Path, skeleton, parent.space );
				}
				var builder = new SkeletonBuilder();
				foreach ( var bone in model.Bones.AllBones )
				{
					var bind = bone.LocalTransform;
					var local = bone.Parent is { } parentBone ? parentBone.LocalTransform.ToLocal( bind ) : bind;
					builder.AddBone( bone.Name, local, bone.Parent?.Name );
				}
				Host.AddBoneMasks( builder, model );
				return builder.Create( Path );
			}
		}
	}
}
