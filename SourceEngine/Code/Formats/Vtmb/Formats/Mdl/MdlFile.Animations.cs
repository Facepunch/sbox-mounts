using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Source1.Vtmb;

internal sealed partial class MdlFile
{
	private const int AnimDescStride = 72;
	private const int AnimBoneStride = 32;
	private const int SeqDescStride = 764;
	private const int EventStride = 76;
	private const int ModelGroupStride = 116;
	private const int MaxAnimationFrames = 65536;

	/// <summary>The channel slot of every channel of a bone outside an animation's mask; an absent channel is -1.</summary>
	private const int Unanimated = -2;

	/// <summary>Sequence flag: the sequence loops.</summary>
	public const int SequenceLooping = 0x1;

	/// <summary>Sequence flag: the sequence is additive over the pose below it.</summary>
	public const int SequenceDelta = 0x4;

	/// <summary>Bone flag: the bone inherits its parent's position but not its rotation.</summary>
	public const int BoneSplitInheritance = 0x2;

	private readonly Image _image;
	private readonly StudioAnimation[] _animations;
	private readonly StudioSequence[] _sequences;
	private readonly string[] _includeModels;

	public int AnimationCount => _animations.Length;
	public int SequenceCount => _sequences.Length;

	public StudioAnimation GetAnimation( int index ) => _animations[index];
	public StudioSequence GetSequence( int index ) => _sequences[index];

	/// <summary>The <c>$includemodel</c> banks this model takes sequences from, as <c>models/</c>-rooted paths.</summary>
	public IReadOnlyList<string> IncludeModels => _includeModels;

	/// <summary>A <c>StudioAnimDesc</c>: one clip's frame data, addressed by sequences.</summary>
	/// <summary>GroundDistance: the last movement record's flat displacement (<c>animation_and_movers.md</c>), 0 without one.</summary>
	public readonly record struct StudioAnimation( string Name, float Fps, int Flags, int NumFrames, long BoneRecords, float GroundDistance = 0f )
	{
		/// <summary>Source's sequence ground speed: the clip's travel over its length, <c>(numframes - 1) / fps</c>.</summary>
		public float GroundSpeed => NumFrames > 1 && Fps > 0f ? GroundDistance / ((NumFrames - 1) / Fps) : 0f;
	}

	/// <summary>
	/// A <c>StudioSeqDesc</c>. <see cref="Animation"/> is the base cell, <c>anim[0][0]</c>; <see cref="Blend"/> carries the whole grid,
	/// the crossfade time and the autolayers when the descriptor's tail fits the image.
	/// </summary>
	public readonly record struct StudioSequence( string Label, string Activity, int Flags, int Animation, int Weight = 0, StudioEvent[] Events = null, SequenceBlend Blend = null, string Chain = null );

	/// <summary>
	/// The descriptor's tail (<c>animation_and_movers.md</c> A.3): the <c>groupsize[0] x groupsize[1]</c> grid of animation indices,
	/// row <c>i0</c> at <c>56 + (i0 * 16 + i1) * 2</c>; each axis's pose parameter (-1 unused) and range; the crossfade time (the
	/// triple at 612, constant within every shipped sequence); and the autolayers, local sequence indices in authored order.
	/// </summary>
	public sealed record SequenceBlend( int Columns, int Rows, int[] Cells, int Param0, float Start0, float End0, int Param1, float Start1, float End1, float Fade, int[] AutoLayers );

	/// <summary>
	/// The label of the sequence an attack chains into (<c>mdl_v2531.md</c>, the melee block's chain index at +0x2E8), or null
	/// when it names none or the block doesn't fit the image.
	/// </summary>
	private static string ReadChain( Image image, long record )
	{
		try
		{
			var chainIndex = image.Int( record + 744 );
			var chain = chainIndex is 0 or -1 ? null : image.RelativeString( record, chainIndex );
			return string.IsNullOrWhiteSpace( chain ) ? null : chain;
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
			return null;
		}
	}

	/// <summary>
	/// <c>Studio_AnimPosition</c> (<c>0x100c57e0</c>): an animation's authored cumulative displacement at <paramref name="frame"/>, walking
	/// its 44-byte movement records piecewise and quadratically inside a block. Zero when it has none.
	/// </summary>
	public Vector3 AnimationPosition( int index, float frame )
	{
		var record = _animDescs[index];
		var position = Vector3.Zero;
		try
		{
			var count = _image.Int( record + 16 );
			var movement = _image.Int( record + 20 );
			if ( count <= 0 || movement <= 0 )
				return position;
			var previous = 0f;
			for ( var i = 0; i < count && i < 256; i++ )
			{
				var m = record + movement + (long)i * 44;
				var end = (float)_image.Int( m );
				if ( end < frame )
				{
					position = _image.Vector( m + 32 );
					previous = end;
					continue;
				}
				var f = end > previous ? (frame - previous) / (end - previous) : 0f;
				var v0 = _image.Float( m + 8 );
				var v1 = _image.Float( m + 12 );
				var d = v0 * f + 0.5f * (v1 - v0) * f * f;
				position += _image.Vector( m + 20 ) * d;
				break;
			}
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
		}
		return position;
	}

	private long[] _animDescs = [];

	/// <summary>A <c>StudioPoseParamDesc</c>: the parameter's name and natural range, and its wrap modulus (0 for none).</summary>
	public readonly record struct StudioPoseParameter( string Name, int Flags, float Start, float End, float Loop );

	/// <summary>Sequence flag: entering the sequence cuts without a crossfade.</summary>
	public const int SequenceNoTransition = 0x2;

	private StudioPoseParameter[] _poseParameters = [];

	public IReadOnlyList<StudioPoseParameter> PoseParameters => _poseParameters;

	/// <summary>Whether each bone is inside an animation's mask: retail's per-bone <c>weight</c>@0, which is binary.</summary>
	public bool[] AnimationMask( int index )
	{
		var mask = new bool[_bones.Length];
		var records = _animations[index].BoneRecords;
		try
		{
			_image.Validate( records, _bones.Length, AnimBoneStride, "animation bone" );
			for ( var bone = 0; bone < mask.Length; bone++ )
				mask[bone] = _image.Float( records + (long)bone * AnimBoneStride ) != 0f;
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
			Array.Fill( mask, true );
		}
		return mask;
	}

	/// <summary>
	/// The descriptor tail, or null when it runs off the image or declares an impossible grid. Seven shipped one-sequence models read
	/// 764 autolayers from a tail that lands in their string table, so the counts are bounded against the model.
	/// </summary>
	private static SequenceBlend ReadBlend( Image image, long record, int sequenceCount, int animationCount )
	{
		try
		{
			var columns = image.Int( record + 572 );
			var rows = image.Int( record + 576 );
			if ( columns is < 1 or > 16 || rows is < 1 or > 16 )
				return null;

			var cells = new int[columns * rows];
			for ( var i0 = 0; i0 < columns; i0++ )
			{
				for ( var i1 = 0; i1 < rows; i1++ )
				{
					var cell = image.Short( record + 56 + (i0 * 16 + i1) * 2 );
					if ( (uint)cell >= animationCount )
						return null;
					cells[i1 * columns + i0] = cell;
				}
			}

			var layerCount = image.Int( record + 660 );
			var layerIndex = image.Int( record + 664 );
			var layers = Array.Empty<int>();
			if ( layerCount is > 0 and <= 8 && layerIndex != 0 )
			{
				layers = new int[layerCount];
				for ( var i = 0; i < layerCount; i++ )
				{
					var layer = image.Int( record + layerIndex + i * 4 );
					if ( (uint)layer >= sequenceCount )
					{
						layers = [];
						break;
					}
					layers[i] = layer;
				}
			}

			var fade = image.Float( record + 612 );
			return new SequenceBlend( columns, rows, cells,
				image.Int( record + 580 ), image.Float( record + 588 ), image.Float( record + 596 ),
				image.Int( record + 584 ), image.Float( record + 592 ), image.Float( record + 600 ),
				float.IsFinite( fade ) && fade >= 0f ? fade : 0.2f, layers );
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
			return null;
		}
	}

	private static StudioPoseParameter[] ReadPoseParameters( Image image )
	{
		try
		{
			var count = image.Int( 384 );
			var index = image.Int( 388 );
			if ( count is <= 0 or > 64 || index <= 0 )
				return [];
			image.Validate( index, count, 20, "pose parameter" );
			var parameters = new StudioPoseParameter[count];
			for ( var i = 0; i < count; i++ )
			{
				var record = index + (long)i * 20;
				parameters[i] = new StudioPoseParameter( image.RelativeString( record, image.Int( record ) ), image.Int( record + 4 ),
					image.Float( record + 8 ), image.Float( record + 12 ), image.Float( record + 16 ) );
			}
			return parameters;
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
			return [];
		}
	}

	/// <summary>
	/// An <c>mstudioevent_t</c> (<c>public/studio.h</c>): the cycle (0..1) it fires at, its event number, type and 64-byte
	/// options string. The server's <c>HandleAnimEvent</c> reads number and options, such as 1003 with "1" for
	/// <c>OnScriptEvent01</c> or <c>OnAnimEvent1</c>.
	/// </summary>
	public readonly record struct StudioEvent( float Cycle, int Event, int Type, string Options );

	/// <summary>A sequence's events at <c>numevents</c>/<c>eventindex</c> (+20/+24), relative to the descriptor. Empty when they don't fit.</summary>
	private static StudioEvent[] ReadEvents( Image image, long record )
	{
		var count = image.Int( record + 20 );
		var index = image.Int( record + 24 );
		if ( count <= 0 || index == 0 )
			return [];
		try
		{
			image.Validate( record + index, count, EventStride, "sequence event" );
			var events = new StudioEvent[count];
			for ( var i = 0; i < count; i++ )
			{
				var e = record + index + (long)i * EventStride;
				events[i] = new StudioEvent( image.Float( e ), image.Int( e + 4 ), image.Int( e + 8 ), image.String( e + 12, 64 ) );
			}
			return events;
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
			return [];
		}
	}

	/// <summary>The final <c>mstudiomovement_t</c>'s cumulative <c>position</c> (at +32, 44-byte records), flat.</summary>
	private static float GroundDistance( Image image, long record )
	{
		var count = image.Int( record + 16 );
		var index = image.Int( record + 20 );
		if ( count <= 0 || index <= 0 )
			return 0f;
		try
		{
			var last = record + index + (long)(count - 1) * 44;
			var x = image.Float( last + 32 );
			var y = image.Float( last + 36 );
			var distance = MathF.Sqrt( x * x + y * y );
			return float.IsFinite( distance ) ? distance : 0f;
		}
		catch ( Exception e ) when ( e is ArgumentOutOfRangeException or InvalidDataException or IndexOutOfRangeException )
		{
			return 0f;
		}
	}

	private void ReadAnimations( Image image, out StudioAnimation[] animations, out StudioSequence[] sequences, out string[] includes )
	{
		image.Validate( _header.LocalAnimIndex, _header.NumLocalAnims, AnimDescStride, "animation" );
		animations = new StudioAnimation[_header.NumLocalAnims];
		for ( var i = 0; i < animations.Length; i++ )
		{
			// Names and the bone record array are relative to the descriptor.
			var record = _header.LocalAnimIndex + (long)i * AnimDescStride;
			animations[i] = new StudioAnimation(
				image.RelativeString( record, image.Int( record ) ).TrimStart( '@' ),
				image.Float( record + 4 ),
				image.Int( record + 8 ),
				image.Int( record + 12 ),
				record + image.Int( record + 48 ),
				GroundDistance( image, record ) );
		}

		// Only the fields up to the base blend cell are read, so a descriptor tail need not fit the image.
		image.Validate( _header.LocalSeqIndex, Math.Max( 0, _header.NumLocalSeq - 1 ), SeqDescStride, "sequence" );
		sequences = new StudioSequence[_header.NumLocalSeq];
		for ( var i = 0; i < sequences.Length; i++ )
		{
			var record = _header.LocalSeqIndex + (long)i * SeqDescStride;
			sequences[i] = new StudioSequence(
				image.RelativeString( record, image.Int( record ) ),
				image.RelativeString( record, image.Int( record + 4 ) ),
				image.Int( record + 8 ),
				image.Short( record + 56 ),
				image.Int( record + 16 ),
				ReadEvents( image, record ),
				ReadBlend( image, record, _header.NumLocalSeq, animations.Length ),
				ReadChain( image, record ) );
		}

		_animDescs = new long[animations.Length];
		for ( var i = 0; i < animations.Length; i++ )
			_animDescs[i] = _header.LocalAnimIndex + (long)i * AnimDescStride;

		_poseParameters = ReadPoseParameters( image );

		image.Validate( _header.IncludeModelIndex, _header.NumIncludeModels, ModelGroupStride, "include model" );
		var paths = new List<string>( _header.NumIncludeModels );
		for ( var i = 0; i < _header.NumIncludeModels; i++ )
		{
			var record = _header.IncludeModelIndex + (long)i * ModelGroupStride;
			var path = image.RelativeString( record, image.Int( record ) ).Replace( '\\', '/' ).TrimStart( '/' );
			if ( path.Length == 0 )
				continue;
			paths.Add( path.StartsWith( "models/", StringComparison.OrdinalIgnoreCase ) ? path : $"models/{path}" );
		}
		includes = paths.ToArray();
	}

	/// <summary>
	/// An animation's decoded tracks, kept as raw samples so a clip costs two bytes per animated channel
	/// and frame. Poses are evaluated per bone and frame, parent-relative.
	/// </summary>
	public sealed class AnimationTracks
	{
		private readonly StudioBone[] _bones;
		private readonly int[] _channels;
		private readonly short[] _samples;

		internal AnimationTracks( StudioBone[] bones, int frames, int[] channels, short[] samples )
		{
			_bones = bones;
			_channels = channels;
			_samples = samples;
			FrameCount = frames;
		}

		public int FrameCount { get; }

		/// <summary>False for a bone whose record has zero weight: it is outside the animation's mask.</summary>
		public bool IsAnimated( int bone ) => _channels[bone * 7] != Unanimated;

		/// <summary>
		/// Whether the bone's position is finite on every frame. Each axis is monotonic in its sample, so it
		/// is finite throughout exactly when it is finite at the track's lowest and highest samples.
		/// </summary>
		public bool IsPositionFinite( int boneIndex )
		{
			ref readonly var bone = ref _bones[boneIndex];
			for ( var axis = 0; axis < 3; axis++ )
			{
				var slot = _channels[boneIndex * 7 + axis];
				var origin = bone.Position[axis];
				if ( slot < 0 )
				{
					if ( !float.IsFinite( origin + 0f ) )
						return false;
					continue;
				}
				var low = short.MaxValue;
				var high = short.MinValue;
				foreach ( var sample in _samples.AsSpan( slot, FrameCount ) )
				{
					low = Math.Min( low, sample );
					high = Math.Max( high, sample );
				}
				var scale = bone.PositionScale[axis];
				if ( !float.IsFinite( origin + low * scale ) || !float.IsFinite( origin + high * scale ) )
					return false;
			}
			return true;
		}

		/// <summary>
		/// Writes one frame's pose of each of <paramref name="bones"/> to <paramref name="pose"/> at the matching
		/// <paramref name="targets"/> index, in order. Position samples are deltas on the bind position; rotation
		/// samples replace the bind component and the result is renormalized.
		/// </summary>
		public void GetPoses( int frame, ReadOnlySpan<int> bones, ReadOnlySpan<int> targets, Span<Transform> pose )
		{
			var samples = _samples;
			for ( var i = 0; i < bones.Length; i++ )
			{
				ref readonly var bone = ref _bones[bones[i]];
				var channels = _channels.AsSpan( bones[i] * 7, 7 );
				var position = new Vector3(
					bone.Position.x + (channels[0] >= 0 ? samples[channels[0] + frame] * bone.PositionScale.x : 0f),
					bone.Position.y + (channels[1] >= 0 ? samples[channels[1] + frame] * bone.PositionScale.y : 0f),
					bone.Position.z + (channels[2] >= 0 ? samples[channels[2] + frame] * bone.PositionScale.z : 0f) );
				var bind = bone.Quaternion;
				var x = channels[3] >= 0 ? samples[channels[3] + frame] * bone.RotationScale.x : bind.x;
				var y = channels[4] >= 0 ? samples[channels[4] + frame] * bone.RotationScale.y : bind.y;
				var z = channels[5] >= 0 ? samples[channels[5] + frame] * bone.RotationScale.z : bind.z;
				var w = channels[6] >= 0 ? samples[channels[6] + frame] * bone.RotationScale.w : bind.w;
				var lengthSquared = x * x + y * y + z * z + w * w;
				var rotation = bind;
				if ( float.IsFinite( lengthSquared ) && lengthSquared > 1e-12f )
				{
					var scale = 1f / MathF.Sqrt( lengthSquared );
					rotation = new Rotation( x * scale, y * scale, z * scale, w * scale );
				}
				pose[targets[i]] = new Transform( position, rotation );
			}
		}
	}

	/// <summary>
	/// Decodes an animation's tracks for every bone, <c>NumFrames</c> samples per stored channel, and
	/// checks that every animated position is finite.
	/// </summary>
	public AnimationTracks DecodeAnimation( int index )
	{
		// Characters share their $includemodel banks, so one bank's animations are decoded for every model that includes
		// it. The tracks are immutable, so the first decode (or its failure) is kept and handed to every later caller.
		var cache = _decoded ??= new object[_animations.Length];
		var cached = Interlocked.CompareExchange( ref cache[index], null, null );
		if ( cached is null )
		{
			try
			{
				cached = DecodeAnimationUncached( index );
			}
			catch ( InvalidDataException e )
			{
				cached = e;
			}
			cached = Interlocked.CompareExchange( ref cache[index], cached, null ) ?? cached;
		}
		return cached is InvalidDataException failure ? throw new InvalidDataException( failure.Message ) : (AnimationTracks)cached;
	}

	private object[] _decoded;

	private AnimationTracks DecodeAnimationUncached( int index )
	{
		var animation = _animations[index];
		var frames = animation.NumFrames;
		if ( frames <= 0 || frames > MaxAnimationFrames )
			throw new InvalidDataException( $"MDL animation '{animation.Name}' has an invalid frame count {frames}." );

		var image = _image;
		image.Validate( animation.BoneRecords, _bones.Length, AnimBoneStride, "animation bone" );

		// Each channel addresses its samples, or is -1 when absent; a masked bone's channels are all Unanimated.
		var channels = new int[_bones.Length * 7];
		var sampleCount = 0;
		for ( var boneIndex = 0; boneIndex < _bones.Length; boneIndex++ )
		{
			// Retail tests the weight before anything else; it is a binary mask, never a blend factor.
			var record = animation.BoneRecords + (long)boneIndex * AnimBoneStride;
			var animated = image.Float( record ) != 0f;
			for ( var channel = 0; channel < 7; channel++ )
			{
				var slot = Unanimated;
				if ( animated )
				{
					slot = image.Int( record + 4 + channel * 4 ) == 0 ? -1 : sampleCount;
					if ( slot >= 0 )
					{
						if ( sampleCount > Array.MaxLength - frames )
							throw new InvalidDataException( $"MDL animation '{animation.Name}' has too many samples." );
						sampleCount += frames;
					}
				}
				channels[boneIndex * 7 + channel] = slot;
			}
		}

		// DecodeChannel writes every sample of its slot.
		var samples = new short[sampleCount];
		var tracks = new AnimationTracks( _bones, frames, channels, samples );
		for ( var boneIndex = 0; boneIndex < _bones.Length; boneIndex++ )
		{
			if ( !tracks.IsAnimated( boneIndex ) )
				continue;
			var record = animation.BoneRecords + (long)boneIndex * AnimBoneStride;
			for ( var channel = 0; channel < 7; channel++ )
			{
				var slot = channels[boneIndex * 7 + channel];
				if ( slot < 0 )
					continue;
				var track = record + image.Int( record + 4 + channel * 4 );
				if ( track < 0 || track + 2 > image.Length )
					throw new InvalidDataException( $"MDL animation '{animation.Name}' channel is outside the file." );
				DecodeChannel( image.Bytes, (int)track, samples.AsSpan( slot, frames ) );
			}
			if ( !tracks.IsPositionFinite( boneIndex ) )
				throw new InvalidDataException( $"MDL animation '{animation.Name}' decodes a non-finite position." );
		}
		return tracks;
	}

	/// <summary>
	/// Decodes a <c>{valid, total}</c> run-length track. A run's frames past its explicit keys hold the
	/// last key. Retail samples lazily and some shipped tracks end mid-run at the end of the image, so
	/// missing keys hold the last readable one and a short track holds its last frame.
	/// </summary>
	private static void DecodeChannel( ReadOnlySpan<byte> image, int position, Span<short> output )
	{
		var frame = 0;
		while ( frame < output.Length && position + 2 <= image.Length )
		{
			int valid = image[position];
			int total = image[position + 1];
			position += 2;
			if ( total == 0 )
				break;
			var run = output.Slice( frame, Math.Min( total, output.Length - frame ) );
			var stored = Math.Min( Math.Min( (image.Length - position) / 2, valid ), run.Length );
			var keys = run[..stored];
			for ( var i = 0; i < stored; i++ )
				keys[i] = BinaryPrimitives.ReadInt16LittleEndian( image.Slice( position + i * 2, 2 ) );
			if ( !BitConverter.IsLittleEndian )
				BinaryPrimitives.ReverseEndianness( keys, keys );
			run[stored..].Fill( stored > 0 ? keys[^1] : (short)0 );
			frame += run.Length;
			position += valid * 2;
		}
		output[frame..].Fill( frame > 0 ? output[frame - 1] : (short)0 );
	}
}
