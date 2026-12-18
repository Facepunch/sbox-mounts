using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Source1;

/// <summary>
/// Titanfall 2 studio models (version 53). The header is reordered and grown, bones and textures changed size,
/// and the VTX/VVD/PHY files are embedded at the end of the .mdl. Sequences keep Source 2013's layout in a larger
/// record, animation descriptors and sections are smaller, and each bone's animation is a fixed record (see
/// <see cref="DecodeRespawnTracks"/>). IK rules and chains aren't read: their records differ and are unverified.
/// </summary>
internal sealed partial class MdlFile
{
	private const int RespawnHeaderSize = 0x2CC;
	private const int RespawnBoneSize = 0xF4;
	private const int RespawnTextureSize = 0x2C;
	private const int RespawnSequenceSize = 0xE8;
	private const int RespawnAnimationSize = 0x5C;

	/// <summary>The size of one mstudioseqdesc_t, the first 0xC0 bytes of which match Source 2013's in both formats.</summary>
	private int SequenceSize => IsRespawn ? RespawnSequenceSize : Unsafe.SizeOf<StudioSeqDesc>();
	private int AnimationSize => IsRespawn ? RespawnAnimationSize : Unsafe.SizeOf<StudioAnimDesc>();

	public bool IsRespawn => _header.Version == 53;
	public (int Offset, int Size) EmbeddedVtx { get; private set; }
	public (int Offset, int Size) EmbeddedVvd { get; private set; }
	public (int Offset, int Size) EmbeddedVvc { get; private set; }
	public (int Offset, int Size) EmbeddedPhy { get; private set; }
	public float DefaultFadeDistance { get; private set; }

	/// <summary>Authored Respawn studio collision contents, interpreted by R2 collision rules.</summary>
	public uint Contents => unchecked((uint)_header.Contents);

	internal static int PeekVersion( Stream stream )
	{
		Span<byte> start = stackalloc byte[8];
		var position = stream.Position;
		stream.ReadExactly( start );
		stream.Position = position;
		return BinaryPrimitives.ReadInt32LittleEndian( start[4..] );
	}

	private static float Single( ReadOnlySpan<byte> data, int offset ) => BinaryPrimitives.ReadSingleLittleEndian( data[offset..] );
	private static Vector3 Vector( ReadOnlySpan<byte> data, int offset ) => new( Single( data, offset ), Single( data, offset + 4 ), Single( data, offset + 8 ) );
	private static Rotation Quaternion( ReadOnlySpan<byte> data, int offset ) =>
		new( Single( data, offset ), Single( data, offset + 4 ), Single( data, offset + 8 ), Single( data, offset + 12 ) );

	private Header ReadRespawnHeader( Stream stream )
	{
		var data = new byte[RespawnHeaderSize];
		stream.ReadExactly( data );
		int I( int offset ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset ) );
		Vector3 V( int offset ) => Vector( data, offset );

		// Offsets are the version 53 header's; 0x5C is the first field after the six bounding vectors.
		var header = new Header
		{
			Id = I( 0x00 ),
			Version = I( 0x04 ),
			Checksum = I( 0x08 ),
			Length = I( 0x50 ),
			EyePosition = V( 0x54 ),
			IllumPosition = V( 0x60 ),
			HullMin = V( 0x6C ),
			HullMax = V( 0x78 ),
			ViewBbMin = V( 0x84 ),
			ViewBbMax = V( 0x90 ),
			Flags = I( 0x9C ),
			NumBones = I( 0xA0 ),
			BoneIndex = I( 0xA4 ),
			NumHitBoxSets = I( 0xB0 ),
			HitBoxSetIndex = I( 0xB4 ),
			NumLocalAnims = I( 0xB8 ),
			LocalAnimIndex = I( 0xBC ),
			NumLocalSeq = I( 0xC0 ),
			LocalSeqIndex = I( 0xC4 ),
			NumTextures = I( 0xD0 ),
			TextureIndex = I( 0xD4 ),
			NumCdTextures = I( 0xD8 ),
			CdTextureIndex = I( 0xDC ),
			NumSkinRef = I( 0xE0 ),
			NumSkinFamilies = I( 0xE4 ),
			SkinIndex = I( 0xE8 ),
			NumBodyParts = I( 0xEC ),
			BodyPartIndex = I( 0xF0 ),
			NumLocalAttachments = I( 0xF4 ),
			LocalAttachmentIndex = I( 0xF8 ),
			NumLocalPoseParams = I( 0x130 ),
			LocalPoseParamOffset = I( 0x134 ),
			SurfacePropOffset = I( 0x138 ),
			KeyValueOffset = I( 0x13C ),
			KeyValueSize = I( 0x140 ),
			Mass = Single( data, 0x14C ),
			Contents = I( 0x150 ),
			NumIncludeModels = I( 0x154 ),
			IncludeModelOffset = I( 0x158 ),
			ConstDirectionLightDot = data[0x164],
			RootLod = data[0x165],
			NumAllowedRootLods = data[0x166],
			VertAnimFixedPointScale = Single( data, 0x174 ),
		};
		DefaultFadeDistance = Single( data, 0x168 );
		IlluminationAttachment = I( 0x188 );
		EmbeddedVtx = (I( 0x1AC ), I( 0x1BC ));
		EmbeddedVvd = (I( 0x1B0 ), I( 0x1C0 ));
		EmbeddedVvc = (I( 0x1B4 ), I( 0x1C4 ));
		EmbeddedPhy = (I( 0x1B8 ), I( 0x1C8 ));
		return header;
	}

	private void ReadRespawnTextures( Stream stream )
	{
		ValidateRange<byte>( stream, _header.TextureIndex, _header.NumTextures * RespawnTextureSize );
		Span<byte> name = stackalloc byte[4];
		for ( var i = 0; i < _header.NumTextures; i++ )
		{
			var start = _header.TextureIndex + (long)i * RespawnTextureSize;
			stream.Position = start;
			stream.ReadExactly( name );
			_materials[i] = new StudioTexture { NameIndex = BinaryPrimitives.ReadInt32LittleEndian( name ) };
			_materialNames[i] = ReadOptionalRelativeString( stream, start, _materials[i].NameIndex ).Replace( '\\', '/' ) + ".vmt";
		}
	}

	private void ReadRespawnBones( Stream stream )
	{
		ValidateRange<byte>( stream, _header.BoneIndex, _header.NumBones * RespawnBoneSize );
		var data = new byte[RespawnBoneSize];
		for ( var i = 0; i < _header.NumBones; i++ )
		{
			var start = _header.BoneIndex + (long)i * RespawnBoneSize;
			stream.Position = start;
			stream.ReadExactly( data );
			int I( int offset ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( offset ) );
			float F( int offset ) => Single( data, offset );
			var bone = new StudioBone
			{
				NameIndex = I( 0x00 ),
				Parent = I( 0x04 ),
				Position = Vector( data, 0x20 ),
				Quaternion = Quaternion( data, 0x2C ),
				Rotation = Vector( data, 0x3C ),
				// 0x48 scale, 0x54 posscale, 0x60 rotscale, 0x6C scalescale
				PositionScale = Vector( data, 0x54 ),
				RotationScale = Vector( data, 0x60 ),
				PoseToBone = new Matrix3x4
				{
					M11 = F( 0x78 ), M12 = F( 0x7C ), M13 = F( 0x80 ), M14 = F( 0x84 ),
					M21 = F( 0x88 ), M22 = F( 0x8C ), M23 = F( 0x90 ), M24 = F( 0x94 ),
					M31 = F( 0x98 ), M32 = F( 0x9C ), M33 = F( 0xA0 ), M34 = F( 0xA4 ),
				},
				Alignment = Quaternion( data, 0xA8 ),
				Flags = I( 0xB8 ),
				ProcType = I( 0xBC ),
				ProcIndex = I( 0xC0 ),
				PhysicsBone = I( 0xC4 ),
				SurfacePropIndex = I( 0xC8 ),
				Contents = I( 0xCC ),
			};
			_bones[i] = bone;
			_boneNames[i] = ReadOptionalRelativeString( stream, start, bone.NameIndex );
			var surface = ReadOptionalRelativeString( stream, start, bone.SurfacePropIndex );
			_boneSurfaceProperties[i] = string.IsNullOrWhiteSpace( surface ) ? SurfaceProperty : surface;
		}
	}

	/// <summary>
	/// r2 mstudioanimdesc_t as Source's: name, fps, flags, frames, movement at 0x14, anim data at 0x20, local hierarchy at
	/// 0x2C, sections at 0x34. Section entries are a single offset each (<see cref="SectionEntrySize"/>). Respawn has no
	/// frame-encoded animations, so that flag is cleared, and its IK rules are left out.
	/// </summary>
	private StudioAnimDesc ReadRespawnAnimationDescriptor( ReadOnlySpan<byte> data ) => new()
	{
		BaseIndex = BinaryPrimitives.ReadInt32LittleEndian( data ),
		NameIndex = BinaryPrimitives.ReadInt32LittleEndian( data[0x04..] ),
		Fps = BinaryPrimitives.ReadSingleLittleEndian( data[0x08..] ),
		Flags = BinaryPrimitives.ReadInt32LittleEndian( data[0x0C..] ) & ~AnimationFrameEncoded,
		NumFrames = BinaryPrimitives.ReadInt32LittleEndian( data[0x10..] ),
		NumMovements = BinaryPrimitives.ReadInt32LittleEndian( data[0x14..] ),
		MovementIndex = BinaryPrimitives.ReadInt32LittleEndian( data[0x18..] ),
		AnimIndex = BinaryPrimitives.ReadInt32LittleEndian( data[0x20..] ),
		NumLocalHierarchy = BinaryPrimitives.ReadInt32LittleEndian( data[0x2C..] ),
		LocalHierarchyIndex = BinaryPrimitives.ReadInt32LittleEndian( data[0x30..] ),
		SectionIndex = BinaryPrimitives.ReadInt32LittleEndian( data[0x34..] ),
		SectionFrames = BinaryPrimitives.ReadInt32LittleEndian( data[0x38..] ),
	};

	/// <summary>Source's sections are (block, offset); Respawn's are just the offset.</summary>
	private int SectionEntrySize => IsRespawn ? 4 : 8;

	/// <summary>
	/// A bone's animation record, one per animated bone in ascending order, 32 bytes: float posscale, byte bone, byte flags,
	/// two pad bytes; rotation at +8 (a Quaternion64, or three mstudioanimvalue_t pointers), position at +16 (a Vector48 or
	/// three pointers), scale at +22 (likewise), and the offset to the next record at +28, zero on the last. Flags 0x02, 0x04
	/// and 0x08 make position, rotation and scale raw values; otherwise they're tracks. 0x10 means no rotation of its own
	/// and 0x01 a delta. Rotation tracks are Euler angles scaled by the bone's rotscale on top of its rotation; position
	/// tracks are scaled by the record's posscale on top of its position. Scale tracks aren't kept.
	/// </summary>
	private void DecodeRespawnTracks( ReadOnlySpan<byte> data, AnimationFrames result, int first, int local, int count )
	{
		var x = new float[count];
		var y = new float[count];
		var z = new float[count];
		var offset = 0;
		var previous = -1;
		while ( true )
		{
			var positionScale = BinaryPrimitives.ReadSingleLittleEndian( data[offset..] );
			int bone = data[offset + 4];
			int flags = data[offset + 5];
			var next = BinaryPrimitives.ReadInt32LittleEndian( data[(offset + 28)..] );
			if ( bone >= BoneCount || bone <= previous )
				break;
			var source = Bones[bone];
			var delta = (flags & 0x01) != 0;

			var rotations = offset + 8;
			var animatedRotation = (flags & (0x04 | 0x10)) == 0;
			var rotation = (flags & 0x04) != 0 ? Quaternion64( data[rotations..] ) : delta ? Rotation.Identity : source.Quaternion;
			if ( animatedRotation )
			{
				DecodeChannel( data, rotations, 0, local, x, source.RotationScale.x );
				DecodeChannel( data, rotations, 1, local, y, source.RotationScale.y );
				DecodeChannel( data, rotations, 2, local, z, source.RotationScale.z );
			}
			var euler = delta ? Vector3.Zero : source.Rotation;
			for ( var i = 0; i < count; i++ )
			{
				result.Rotations[(first + i) * BoneCount + bone] = animatedRotation
					? AngleQuaternion( euler.x + x[i], euler.y + y[i], euler.z + z[i] )
					: rotation;
			}

			var positions = offset + 16;
			var animatedPosition = (flags & 0x02) == 0;
			var position = animatedPosition ? delta ? Vector3.Zero : source.Position : Vector48( data[positions..] );
			if ( animatedPosition )
			{
				DecodeChannel( data, positions, 0, local, x, positionScale );
				DecodeChannel( data, positions, 1, local, y, positionScale );
				DecodeChannel( data, positions, 2, local, z, positionScale );
			}
			for ( var i = 0; i < count; i++ )
			{
				result.Positions[(first + i) * BoneCount + bone] = animatedPosition
					? position + new Vector3( x[i], y[i], z[i] )
					: position;
			}

			if ( next <= 0 )
				break;
			previous = bone;
			offset += next;
		}
	}

	/// <summary>
	/// Per-frame root motion (from the descriptor's offset at 0x1C), up to a frame: four scales (x, y,
	/// z, yaw), then four 16-bit offsets from the block to mstudioanimvalue_t tracks of the distance covered so far, zero for
	/// none. Respawn's animations carry this instead of Source's movement pieces.
	/// </summary>
	private (Vector3 Position, float Yaw) ReadRespawnFrameMovement( byte[] data, int index, float frame )
	{
		var descriptor = checked((int)(_header.LocalAnimIndex + (long)index * AnimationSize));
		var offset = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( descriptor + 0x1C, 4 ) );
		if ( offset <= 0 || !float.IsFinite( frame ) || frame < 0 )
			return default;
		var block = checked(descriptor + offset);
		var whole = (int)frame;
		var fraction = frame - whole;
		Span<float> values = stackalloc float[4];
		Span<float> sample = stackalloc float[2];
		for ( var axis = 0; axis < 4; axis++ )
		{
			var scale = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( block + axis * 4, 4 ) );
			int track = BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( block + 16 + axis * 2, 2 ) );
			if ( track <= 0 || !float.IsFinite( scale ) )
				continue;
			DecodeRun( data, block + track, 0, sample[..1], scale );
			var start = sample[0];
			DecodeRun( data, block + track, whole, sample, scale );
			values[axis] = float.Lerp( sample[0], sample[1], fraction ) - start;
		}
		return (new Vector3( values[0], values[1], values[2] ), values[3]);
	}

	/// <summary>
	/// Respawn's direction blends (bt_combat_run_all_directions) carry no footsteps: those are on the forward sequence they
	/// blend from (bt_combat_run_forward, else ..._forward_noaim), so the blend takes its events at the same points of the cycle.
	/// </summary>
	internal static void BorrowDirectionEvents( SourceModelSequenceData[] sequences )
	{
		const string Blend = "_all_directions";
		var byName = sequences.GroupBy( x => x.Name, StringComparer.OrdinalIgnoreCase ).ToDictionary( x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase );
		foreach ( var sequence in sequences )
		{
			if ( sequence.Name?.EndsWith( Blend, StringComparison.OrdinalIgnoreCase ) != true
				|| sequence.Events?.Any( e => e.Name.StartsWith( "AE_FOOTSTEP", StringComparison.Ordinal ) ) == true )
				continue;
			var stem = sequence.Name[..^Blend.Length];
			var forward = new[] { "_forward", "_forward_noaim" }.Select( x => byName.GetValueOrDefault( stem + x ) ).FirstOrDefault( x => x?.Events is { Length: > 0 } );
			if ( forward is null )
				continue;
			var own = sequence.Events ?? [];
			sequence.Events = own.Concat( forward.Events.Where( e => !own.Any( o => o.Name == e.Name && o.Options == e.Options && o.Cycle == e.Cycle ) ) )
				.OrderBy( e => e.Cycle ).ToArray();
		}
	}
}
