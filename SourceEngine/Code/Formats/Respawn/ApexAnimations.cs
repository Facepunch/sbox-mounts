using System;
using System.Buffers.Binary;
using System.Text;

namespace Source1;

/// <summary>
/// Parses Apex Legends' animation rigs (<c>arig</c>), sequences (<c>aseq</c>), and RLE animation data (<c>asqd</c>)
/// into <see cref="MdlFile.ImportedAnimations"/> for s&amp;box's <see cref="SourceAnimations"/> pipeline.
/// </summary>
internal static class ApexAnimations
{
	private const float FixedRotScale = 0.00019175345f;
	private const float FixedScaleScale = 0.0030518509f;

	// Sequence flags (mstudioseqdesc_v18_t.flags)
	private const int SeqLooping = 0x0001;
	private const int SeqSnap = 0x0002;
	private const int SeqDelta = 0x0004;
	private const int SeqAutoplay = 0x0008;
	private const int SeqRealTime = 0x0100;

	// Animdesc flags (mstudioanimdesc_v19_1_t.flags)
	private const int AnimDelta = 0x0004;
	private const int AnimFrameMovement = 0x10000;
	private const int AnimValid = 0x20000;
	private const int AnimDatapoint = 0x200000;

	// Per-bone RLE bitflags
	private const int BoneFlagPos = 0x01;
	private const int BoneFlagRot = 0x02;
	private const int BoneFlagScale = 0x04;
	private const int BoneFlagData = 0x07;

	// mstudio_rle_anim_t.flags (top 3 bits)
	private const int RleAnimScale = 0x01;
	private const int RleAnimRot = 0x02;
	private const int RleAnimPos = 0x04;

	private static readonly byte[] FrameBitCountLut = [0, 2, 4, 0];
	private static readonly float[] FrameValOffsetLut = [0f, 3f, 15f, 0f];
	private static readonly byte[] AnimSeekLut =
	[
		1, 15, 16,  2,  7,  8,  2, 15, 0,  3, 15, 0,  4, 15, 0,  5, 15, 0,
		6, 15,  0,  7, 15,  0,  2, 15, 2,  3, 15, 2,  4, 15, 2,  5, 15, 2,
		6, 15,  2,  7, 15,  2,  2, 15, 4,  3, 15, 4,  4, 15, 4,  5, 15, 4,
		6, 15,  4,  7, 15,  4,
	];

	internal readonly record struct RigBone( string Name, int Parent, Vector3 Pos, Rotation Quat, Vector3 RotEuler, Vector3 Scale );

	private readonly record struct PoseParam( string Name, float Start, float End, float Loop );

	private static int FixOffset( ushort offset ) => (offset & 0xFFFE) << (4 * (offset & 1));

	private static string ReadNullString( byte[] data, int offset )
	{
		if ( offset <= 0 || offset >= data.Length )
			return "";
		var span = data.AsSpan( offset );
		var end = span.IndexOf( (byte)0 );
		return Encoding.UTF8.GetString( end < 0 ? span : span[..end] );
	}

	private static Vector3 ReadVector3( ReadOnlySpan<byte> s ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( s ),
		BinaryPrimitives.ReadSingleLittleEndian( s[4..] ),
		BinaryPrimitives.ReadSingleLittleEndian( s[8..] ) );

	private static Rotation ReadQuaternion( ReadOnlySpan<byte> s )
	{
		var x = BinaryPrimitives.ReadSingleLittleEndian( s );
		var y = BinaryPrimitives.ReadSingleLittleEndian( s[4..] );
		var z = BinaryPrimitives.ReadSingleLittleEndian( s[8..] );
		var w = BinaryPrimitives.ReadSingleLittleEndian( s[12..] );
		var lenSq = x * x + y * y + z * z + w * w;
		return float.IsFinite( lenSq ) && lenSq > 1e-8f
			? new Rotation( x, y, z, w ).Normal : Rotation.Identity;
	}

	private static float Float16( ReadOnlySpan<byte> s )
	{
		var v = (float)BitConverter.UInt16BitsToHalf( BinaryPrimitives.ReadUInt16LittleEndian( s ) );
		return float.IsNaN( v ) ? 0f : Math.Clamp( v, -65504f, 65504f );
	}

	private static Vector3 ReadVector48( ReadOnlySpan<byte> s ) => new( Float16( s ), Float16( s[2..] ), Float16( s[4..] ) );

	private static Rotation ReadQuaternion64( ReadOnlySpan<byte> s )
	{
		var bits = BinaryPrimitives.ReadUInt64LittleEndian( s );
		var x = ((int)(bits & 0x1FFFFFUL) - 1048576) / 1048576.5f;
		var y = ((int)((bits >> 21) & 0x1FFFFFUL) - 1048576) / 1048576.5f;
		var z = ((int)((bits >> 42) & 0x1FFFFFUL) - 1048576) / 1048576.5f;
		var wSq = MathF.Max( 0f, 1f - (x * x + y * y + z * z) );
		var w = MathF.Sqrt( wSq );
		if ( (bits >> 63) != 0 ) w = -w;
		var lenSq = x * x + y * y + z * z + w * w;
		return float.IsFinite( lenSq ) && lenSq > 1e-8f
			? new Rotation( x, y, z, w ).Normal : Rotation.Identity;
	}

	/// <summary>Parses bones (including base RadianEuler &amp; scale for animation decoding) from a studiohdr v16–v21 buffer.</summary>
	internal static RigBone[] ParseRigBones( byte[] hdr )
	{
		if ( hdr is null || hdr.Length < 0xE0 )
			return [];

		var boneCount = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x74 ) );
		if ( boneCount == 0 || boneCount > 1024 )
			return [];

		var boneHdrOffset = FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x76 ) ) );
		var boneDataOffset = FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x78 ) ) );
		var linearBoneOffset = FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xDA ) ) );

		var names = new string[boneCount];
		var usedNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < boneCount; i++ )
		{
			var entryOfs = boneHdrOffset + i * 12;
			var rawName = entryOfs + 12 <= hdr.Length
				? ReadNullString( hdr, entryOfs + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( entryOfs + 10 ) ) ) )
				: "";
			var name = string.IsNullOrWhiteSpace( rawName ) ? $"_bone{i}" : rawName;
			if ( !usedNames.Add( name ) )
				name = $"{name}_{i}";
			names[i] = name;
		}

		var result = new RigBone[boneCount];

		if ( linearBoneOffset > 0 && linearBoneOffset + 18 <= hdr.Length )
		{
			var lb = hdr.AsSpan( linearBoneOffset );
			var lbCount = BinaryPrimitives.ReadUInt16LittleEndian( lb );
			if ( lbCount >= boneCount )
			{
				var parentOfs = linearBoneOffset + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( lb[4..] ) );
				var posOfs = linearBoneOffset + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( lb[6..] ) );
				var quatOfs = linearBoneOffset + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( lb[8..] ) );
				var rotRaw = BinaryPrimitives.ReadUInt16LittleEndian( lb[10..] );
				var rotOfs = rotRaw != 0 ? linearBoneOffset + FixOffset( rotRaw ) : 0;
				var scaleRaw = BinaryPrimitives.ReadUInt16LittleEndian( lb[16..] );
				var scaleOfs = scaleRaw != 0 ? linearBoneOffset + FixOffset( scaleRaw ) : 0;

				var hasRot = rotOfs > 0 && rotOfs + boneCount * 12 <= hdr.Length;
				var hasScale = scaleOfs > 0 && scaleOfs + boneCount * 12 <= hdr.Length;

				if ( parentOfs + boneCount * 2 <= hdr.Length
					&& posOfs + boneCount * 12 <= hdr.Length
					&& quatOfs + boneCount * 16 <= hdr.Length )
				{
					// In Apex v19+, linearbone parent table is int16[] (2B/bone); v16-v18 used int32[] (4B/bone).
					var isInt32Parent = boneCount >= 4 && posOfs > parentOfs && (posOfs - parentOfs) >= boneCount * 4 && parentOfs + boneCount * 4 <= hdr.Length;
					for ( var i = 0; i < boneCount; i++ )
					{
						var parent = isInt32Parent
							? BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( parentOfs + i * 4 ) )
							: BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( parentOfs + i * 2 ) );
						if ( parent < -1 || parent >= boneCount || parent == i ) parent = -1;
						var pos = ReadVector3( hdr.AsSpan( posOfs + i * 12 ) );
						var quat = ReadQuaternion( hdr.AsSpan( quatOfs + i * 16 ) );
						var rot = hasRot ? ReadVector3( hdr.AsSpan( rotOfs + i * 12 ) ) : Vector3.Zero;
						var scale = hasScale ? ReadVector3( hdr.AsSpan( scaleOfs + i * 12 ) ) : Vector3.One;
						if ( !float.IsFinite( scale.x ) || !float.IsFinite( scale.y ) || !float.IsFinite( scale.z ) )
							scale = Vector3.One;
						result[i] = new RigBone( names[i], parent, pos, quat, rot, scale );
					}
					BreakBoneCycles( result );
					return result;
				}
			}
		}

		for ( var i = 0; i < boneCount; i++ )
		{
			var parent = -1;
			var dataOfs = boneDataOffset + i * 16;
			if ( dataOfs + 2 <= hdr.Length )
			{
				parent = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( dataOfs ) );
				if ( parent < -1 || parent >= boneCount || parent == i ) parent = -1;
			}
			result[i] = new RigBone( names[i], parent, Vector3.Zero, Rotation.Identity, Vector3.Zero, Vector3.One );
		}
		BreakBoneCycles( result );
		return result;
	}

	private static void BreakBoneCycles( RigBone[] bones )
	{
		var state = new byte[bones.Length]; // 0=unvisited, 1=visiting, 2=done
		for ( var i = 0; i < bones.Length; i++ )
		{
			if ( state[i] == 2 ) continue;
			var cur = i;
			while ( cur >= 0 && cur < bones.Length && state[cur] == 0 )
			{
				state[cur] = 1;
				var p = bones[cur].Parent;
				if ( p >= 0 && p < bones.Length && state[p] == 1 )
				{
					bones[cur] = bones[cur] with { Parent = -1 };
					break;
				}
				cur = p;
			}
			cur = i;
			while ( cur >= 0 && cur < bones.Length && state[cur] == 1 )
			{
				state[cur] = 2;
				cur = bones[cur].Parent;
			}
		}
	}

	private static PoseParam[] ParsePoseParameters( byte[] hdr )
	{
		if ( hdr is null || hdr.Length < 0xA6 )
			return [];
		var count = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xA2 ) );
		var ofsRaw = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xA4 ) );
		if ( count == 0 || count > 256 || ofsRaw == 0 )
			return [];

		var baseOfs = FixOffset( ofsRaw );
		var list = new List<PoseParam>( count );
		for ( var i = 0; i < count; i++ )
		{
			var entryOfs = baseOfs + i * 16;
			if ( entryOfs + 16 > hdr.Length ) break;
			var nameOfs = entryOfs + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( entryOfs ) ) );
			var name = ReadNullString( hdr, nameOfs );
			var start = BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( entryOfs + 4 ) );
			var end = BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( entryOfs + 8 ) );
			var loop = BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( entryOfs + 12 ) );
			if ( !float.IsFinite( start ) ) start = 0;
			if ( !float.IsFinite( end ) ) end = 1;
			if ( !float.IsFinite( loop ) ) loop = 0;
			list.Add( new PoseParam( name, start, end, loop ) );
		}
		return list.ToArray();
	}

	/// <summary>
	/// Imports all sequences referenced directly by the model or by any of its <c>arig</c> rigs.
	/// Returns null when the model has no bones or no decodable sequences.
	/// </summary>
	internal static MdlFile.ImportedAnimations Import( ApexAssets assets, ApexAssets.ModelRecord modelRecord, RigBone[] modelBones, int[] topoOrder = null, Rotation? upright = null )
	{
		if ( modelBones is null || modelBones.Length == 0 )
			return null;

		var hasRigs = modelRecord.AnimRigGuids is { Length: > 0 };
		var hasSeqs = modelRecord.AnimSeqGuids is { Length: > 0 };
		if ( !hasRigs && !hasSeqs )
			return null;

		// Build ordered bone table matching SkeletonBuilder's topological bone order.
		var orderedBones = new RigBone[modelBones.Length];
		var modelBoneByName = new Dictionary<string, int>( modelBones.Length, StringComparer.OrdinalIgnoreCase );
		var modelBind = new Transform[modelBones.Length];
		for ( var k = 0; k < modelBones.Length; k++ )
		{
			var origIdx = topoOrder is not null && k < topoOrder.Length ? topoOrder[k] : k;
			var bone = modelBones[origIdx];
			orderedBones[k] = bone;
			modelBoneByName.TryAdd( bone.Name, k );
			modelBind[k] = bone.Parent < 0 && upright is { } uRot
				? new Transform( uRot * bone.Pos, (uRot * bone.Quat).Normal )
				: new Transform( bone.Pos, bone.Quat );
		}

		var clips = new List<MdlFile.ImportedAnimation>();
		var seenSeqNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var seenClipNames = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var poseParamByName = new Dictionary<string, PoseParam>( StringComparer.OrdinalIgnoreCase );
		var boneMasks = new List<(string Name, float[] Weights)>();

		// Collect model's own pose parameters first.
		var modelPoseParams = ParsePoseParameters( modelRecord.StudioHdr );
		foreach ( var p in modelPoseParams )
			if ( !string.IsNullOrEmpty( p.Name ) )
				poseParamByName.TryAdd( p.Name, p );

		// Helper to process a sequence GUID list against a specific rig skeleton & pose-parameter table.
		void ProcessSequences( ulong[] seqGuids, RigBone[] rigBones, PoseParam[] rigPoseParams )
		{
			if ( seqGuids is null || seqGuids.Length == 0 || rigBones.Length == 0 )
				return;

			// Map skeleton bone index (in topological order) -> rig bone index (by name).
			var modelToRig = new int[orderedBones.Length];
			Array.Fill( modelToRig, -1 );
			for ( var rb = 0; rb < rigBones.Length; rb++ )
			{
				if ( modelBoneByName.TryGetValue( rigBones[rb].Name, out var mb ) && modelToRig[mb] < 0 )
					modelToRig[mb] = rb;
			}

			foreach ( var p in rigPoseParams )
				if ( !string.IsNullOrEmpty( p.Name ) )
					poseParamByName.TryAdd( p.Name, p );

			foreach ( var seqGuid in seqGuids )
			{
				if ( seqGuid == 0 || assets.GetAnimSeq( seqGuid ) is not { } seqRec )
					continue;
				ImportSequence( assets, seqRec, rigBones, rigPoseParams, orderedBones, modelBind, modelToRig,
					seenSeqNames, seenClipNames, boneMasks, clips );
			}
		}

		// 1) Model-owned sequences (use model's own skeleton).
		if ( hasSeqs )
			ProcessSequences( modelRecord.AnimSeqGuids, modelBones, modelPoseParams );

		// 2) Rig-owned sequences (each arig carries its own skeleton and pose parameters).
		if ( hasRigs )
		{
			foreach ( var rigGuid in modelRecord.AnimRigGuids )
			{
				if ( rigGuid == 0 || assets.GetAnimRig( rigGuid ) is not { } rigRec )
					continue;
				var rigBones = ParseRigBones( rigRec.StudioHdr );
				if ( rigBones.Length == 0 )
					rigBones = modelBones;
				var rigParams = ParsePoseParameters( rigRec.StudioHdr );
				if ( rigParams.Length == 0 )
					rigParams = modelPoseParams;
				ProcessSequences( rigRec.AnimSeqGuids, rigBones, rigParams );
			}
		}

		// 3) Mobile Sheila shares all 154 bones with the mounted turret viewmodel, which carries the real reload/reloadempty animations.
		if ( !seenSeqNames.Contains( "reload" )
			&& modelRecord.Name.Contains( "ptpov_rampart_turret_mobile", StringComparison.OrdinalIgnoreCase )
			&& assets.TryGetModelGuid( "mdl/weapons/rampart_turret/ptpov_rampart_turret.rmdl", out var mountedSheilaGuid )
			&& assets.GetModelRecord( mountedSheilaGuid ) is { } mountedSheila )
		{
			var mountedBones = ParseRigBones( mountedSheila.StudioHdr );
			if ( mountedBones.Length > 0 )
			{
				var mountedParams = ParsePoseParameters( mountedSheila.StudioHdr );
				if ( mountedSheila.AnimSeqGuids is { Length: > 0 } )
					ProcessSequences( mountedSheila.AnimSeqGuids, mountedBones, mountedParams );
				if ( mountedSheila.AnimRigGuids is { Length: > 0 } )
				{
					foreach ( var rigGuid in mountedSheila.AnimRigGuids )
					{
						if ( rigGuid == 0 || assets.GetAnimRig( rigGuid ) is not { } rigRec ) continue;
						var rigBones = ParseRigBones( rigRec.StudioHdr );
						if ( rigBones.Length == 0 ) rigBones = mountedBones;
						var rigParams = ParsePoseParameters( rigRec.StudioHdr );
						if ( rigParams.Length == 0 ) rigParams = mountedParams;
						ProcessSequences( rigRec.AnimSeqGuids, rigBones, rigParams );
					}
				}
			}
		}

		if ( clips.Count == 0 )
			return null;

		var poseParams = poseParamByName.Values
			.Select( p => new SourceModelPoseParameterData { Name = p.Name, Min = p.Start, Max = p.End, Loop = p.Loop } )
			.ToArray();

		return new MdlFile.ImportedAnimations(
			clips,
			poseParams,
			boneMasks,
			[],
			[],
			[] );
	}

	private static void ImportSequence(
		ApexAssets assets,
		ApexAssets.AnimSeqRecord seqRec,
		RigBone[] rigBones,
		PoseParam[] rigPoseParams,
		RigBone[] modelBones,
		Transform[] modelBind,
		int[] modelToRig,
		HashSet<string> seenSeqNames,
		HashSet<string> seenClipNames,
		List<(string Name, float[] Weights)> boneMasks,
		List<MdlFile.ImportedAnimation> clips )
	{
		var data = seqRec.Data;
		if ( data is null || data.Length < 0x64 )
			return;

		var rawName = ReadNullString( data, FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x00 ) ) ) );
		if ( string.IsNullOrWhiteSpace( rawName ) )
		{
			rawName = System.IO.Path.GetFileNameWithoutExtension( seqRec.Name );
			if ( string.IsNullOrWhiteSpace( rawName ) )
				return;
		}

		// Prefer short clip name (strip animseq/.../ directory and .rseq extension); fall back to full sanitized name on collision.
		var norm = rawName.Replace( '\\', '/' );
		var shortName = norm.EndsWith( ".rseq", StringComparison.OrdinalIgnoreCase )
			? System.IO.Path.GetFileNameWithoutExtension( norm )
			: norm.Contains( '/' ) ? norm[(norm.LastIndexOf( '/' ) + 1)..] : norm;
		var seqName = !string.IsNullOrWhiteSpace( shortName ) && seenSeqNames.Add( shortName )
			? shortName
			: norm.Replace( '/', '_' );
		if ( seqName != shortName && !seenSeqNames.Add( seqName ) )
			return;

		var activity = ReadNullString( data, FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x02 ) ) ) );
		var seqFlags = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 0x04 ) );
		var actWeight = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x0A ) );
		var numEvents = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x0C ) );
		var eventIdxRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x0E ) );
		var animIdxRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x2A ) );
		var paramIdx0 = BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( 0x2C ) );
		var paramIdx1 = BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( 0x2E ) );
		var paramStart0 = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 0x30 ) );
		var paramStart1 = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 0x34 ) );
		var paramEnd0 = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 0x38 ) );
		var paramEnd1 = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 0x3C ) );
		var fadeIn = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 0x40 ) );
		var fadeOut = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( 0x44 ) );
		var weightListRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x52 ) );
		int gx = data[0x54];
		int gy = data[0x55];
		var poseKeyRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x56 ) );
		var actModIdxRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x60 ) );
		var numActMods = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 0x62 ) );

		var animCount = gx * gy;
		if ( animCount <= 0 || animCount > 256 || animIdxRaw == 0 )
			return;

		var animIndexTableOfs = FixOffset( animIdxRaw );
		if ( animIndexTableOfs + animCount * 2 > data.Length )
			return;

		var isV19_1 = seqRec.Version >= 11;
		var flagWidth = seqRec.Version >= 13 ? 6 : 4;

		// Parse each animdesc in the grid.
		var animOffsets = new int[animCount];
		var animFps = new float[animCount];
		var animFrames = new int[animCount];
		var animFlags = new int[animCount];
		var animAsqdGuids = new ulong[animCount];
		var anyValid = false;

		for ( var i = 0; i < animCount; i++ )
		{
			var ofs = FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animIndexTableOfs + i * 2 ) ) );
			animOffsets[i] = ofs;
			if ( ofs <= 0 || ofs + 0x30 > data.Length )
				return;

			var fps = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( ofs + 0x00 ) );
			var aFlags = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( ofs + 0x04 ) );
			var numFrames = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( ofs + 0x08 ) );
			if ( !float.IsFinite( fps ) || fps <= 0f || fps > 2048f || numFrames <= 0 || numFrames > 0x20000 )
				return;

			animFps[i] = fps;
			animFlags[i] = aFlags;
			animFrames[i] = numFrames;
			if ( isV19_1 )
			{
				var asqdGuid = BinaryPrimitives.ReadUInt64LittleEndian( data.AsSpan( ofs + 0x18 ) );
				animAsqdGuids[i] = asqdGuid;
				if ( (aFlags & AnimValid) != 0 && (aFlags & AnimDatapoint) == 0 && (asqdGuid == 0 || assets.GetAnimSeqData( asqdGuid ) is not null) )
					anyValid = true;
			}
			else if ( (aFlags & AnimValid) != 0 && (aFlags & AnimDatapoint) == 0 )
			{
				anyValid = true;
			}
		}

		// Even non-ANIM_VALID sequences (static bind-pose / zero-delta) are valid if frame count > 0.
		if ( !anyValid && animFrames[0] <= 0 )
			return;

		// Parse events (mstudioevent_v16_t: 20B each).
		SourceModelSequenceData.Event[] events = [];
		if ( numEvents > 0 && numEvents <= 256 && eventIdxRaw != 0 )
		{
			var evBase = FixOffset( eventIdxRaw );
			var evList = new List<SourceModelSequenceData.Event>( numEvents );
			for ( var i = 0; i < numEvents; i++ )
			{
				var eOfs = evBase + i * 20;
				if ( eOfs + 20 > data.Length ) break;
				var cycle = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( eOfs + 0x00 ) );
				var evId = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( eOfs + 0x04 ) );
				var evType = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( eOfs + 0x08 ) );
				var optRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( eOfs + 0x10 ) );
				var nameRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( eOfs + 0x12 ) );
				var options = optRaw != 0 ? ReadNullString( data, eOfs + FixOffset( optRaw ) ) : "";
				var evName = nameRaw != 0 ? ReadNullString( data, eOfs + FixOffset( nameRaw ) ) : "";
				if ( !float.IsFinite( cycle ) ) cycle = 0f;
				evList.Add( new SourceModelSequenceData.Event
				{
					Cycle = Math.Clamp( cycle, 0f, 1f ),
					Id = evId,
					Type = evType,
					Name = evName,
					Options = options,
				} );
			}
			events = evList.ToArray();
		}

		// Parse activity modifiers (mstudioactivitymodifier_v16_t: 4B each).
		string[] actMods = [];
		if ( numActMods > 0 && numActMods <= 64 && actModIdxRaw != 0 )
		{
			var modBase = FixOffset( actModIdxRaw );
			var modList = new List<string>( numActMods );
			for ( var i = 0; i < numActMods; i++ )
			{
				var mOfs = modBase + i * 4;
				if ( mOfs + 4 > data.Length ) break;
				var mNameRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( mOfs ) );
				var negate = data[mOfs + 2] != 0;
				if ( mNameRaw == 0 || negate ) continue;
				var modName = ReadNullString( data, mOfs + FixOffset( mNameRaw ) );
				if ( !string.IsNullOrWhiteSpace( modName ) )
					modList.Add( modName );
			}
			actMods = modList.ToArray();
		}

		// Parse weight list -> optional bone mask (when some bones have weight < 1).
		string boneMaskName = null;
		if ( weightListRaw != 0 && weightListRaw != 3 && boneMasks.Count < 64 )
		{
			var hasPartial = false;
			var weights = new float[modelBones.Length];
			if ( weightListRaw == 1 )
			{
				hasPartial = true;
			}
			else
			{
				var wOfs = FixOffset( weightListRaw );
				if ( wOfs + rigBones.Length * 4 <= data.Length )
				{
					var anyZero = false;
					var anyNonZero = false;
					for ( var mb = 0; mb < modelBones.Length; mb++ )
					{
						var rb = modelToRig[mb];
						var w = rb >= 0 ? BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( wOfs + rb * 4 ) ) : 0f;
						if ( !float.IsFinite( w ) ) w = 0f;
						w = Math.Clamp( w, 0f, 1f );
						weights[mb] = w;
						if ( w < 0.999f ) anyZero = true;
						if ( w > 0.001f ) anyNonZero = true;
					}
					hasPartial = anyZero && anyNonZero;
				}
			}

			if ( hasPartial )
			{
				boneMaskName = FindOrAddMask( boneMasks, weights );
			}
		}

		var looping = (seqFlags & SeqLooping) != 0;
		var delta = (seqFlags & SeqDelta) != 0;
		var snap = (seqFlags & SeqSnap) != 0;
		var realTime = (seqFlags & SeqRealTime) != 0;

		if ( !float.IsFinite( fadeIn ) || fadeIn < 0 ) fadeIn = 0.2f;
		if ( !float.IsFinite( fadeOut ) || fadeOut < 0 ) fadeOut = 0.2f;

		// Pick the neutral cell for the primary sequence clip (closest to param = 0).
		var neutralX = FindNeutralCell( gx, paramIdx0, paramStart0, paramEnd0, rigPoseParams, data, poseKeyRaw, 0 );
		var neutralY = FindNeutralCell( gy, paramIdx1, paramStart1, paramEnd1, rigPoseParams, data, poseKeyRaw, 1 );
		var primaryCell = neutralX + neutralY * gx;
		if ( primaryCell < 0 || primaryCell >= animCount ) primaryCell = 0;

		// Build blend grid axes & cell clip names when groupsize > 1.
		SourceModelSequenceData.BlendAxis[] blendAxes = [];
		string[] blendGrid = [];
		Vector3[] blendGridMovement = [];
		float[] blendGridSpeeds = [];

		var isGrid = animCount > 1 && (
			(gx > 1 && paramIdx0 >= 0 && paramIdx0 < rigPoseParams.Length) ||
			(gy > 1 && paramIdx1 >= 0 && paramIdx1 < rigPoseParams.Length));

		if ( isGrid )
		{
			var axesList = new List<SourceModelSequenceData.BlendAxis>( 2 );
			if ( gx > 1 && paramIdx0 >= 0 && paramIdx0 < rigPoseParams.Length )
				axesList.Add( BuildBlendAxis( rigPoseParams[paramIdx0], gx, paramStart0, paramEnd0, data, poseKeyRaw, 0, gx ) );
			if ( gy > 1 && paramIdx1 >= 0 && paramIdx1 < rigPoseParams.Length )
				axesList.Add( BuildBlendAxis( rigPoseParams[paramIdx1], gy, paramStart1, paramEnd1, data, poseKeyRaw, 1, gx ) );

			if ( axesList.Count > 0 )
			{
				blendAxes = axesList.ToArray();
				blendGrid = new string[animCount];
				blendGridMovement = new Vector3[animCount];
				blendGridSpeeds = new float[animCount];

				for ( var cell = 0; cell < animCount; cell++ )
				{
					var cellName = $"{seqName}__cell_{cell}";
					blendGrid[cell] = cellName;
					var (move, speed) = ReadMovementSummary( data, animOffsets[cell], animFlags[cell], animFrames[cell], animFps[cell] );
					blendGridMovement[cell] = move;
					blendGridSpeeds[cell] = speed;

					if ( seenClipNames.Add( cellName ) )
					{
						var capturedCell = cell;
						clips.Add( new MdlFile.ImportedAnimation(
							cellName,
							animFps[capturedCell],
							looping,
							animFrames[capturedCell],
							() => DecodeAnimFrames( assets, seqRec, animOffsets[capturedCell], animFlags[capturedCell], animFrames[capturedCell],
								animAsqdGuids[capturedCell], isV19_1, flagWidth, rigBones, modelBind, modelToRig ),
							Metadata: null,
							Delta: delta ) );
					}
				}
			}
		}

		var (primaryMove, primarySpeed) = ReadMovementSummary( data, animOffsets[primaryCell], animFlags[primaryCell], animFrames[primaryCell], animFps[primaryCell] );

		// Deprioritize *_TEMP placeholder sequences so real clips (idle, crouch, etc.) always win activity lookup.
		if ( seqName.EndsWith( "_TEMP", StringComparison.OrdinalIgnoreCase ) )
			activity = "";

		var metadata = new SourceModelSequenceData
		{
			Name = seqName,
			Activity = activity,
			ActivityWeight = actWeight,
			ActivityModifiers = actMods,
			Looping = looping,
			RealTime = realTime,
			Snap = snap,
			Delta = delta,
			FadeIn = fadeIn,
			FadeOut = fadeOut,
			BoneMask = boneMaskName,
			Events = events,
			Movement = primaryMove,
			GroundSpeed = primarySpeed,
			BlendAxes = blendAxes,
			BlendGrid = blendGrid,
			BlendGridMovement = blendGridMovement,
			BlendGridSpeeds = blendGridSpeeds,
		};

		if ( seenClipNames.Add( seqName ) )
		{
			var capturedPrimary = primaryCell;
			clips.Add( new MdlFile.ImportedAnimation(
				seqName,
				animFps[capturedPrimary],
				looping,
				animFrames[capturedPrimary],
				() => DecodeAnimFrames( assets, seqRec, animOffsets[capturedPrimary], animFlags[capturedPrimary], animFrames[capturedPrimary],
					animAsqdGuids[capturedPrimary], isV19_1, flagWidth, rigBones, modelBind, modelToRig ),
				metadata,
				Delta: delta ) );
		}
	}

	private static int FindNeutralCell( int count, short paramIdx, float start, float end, PoseParam[] poseParams, byte[] data, ushort poseKeyRaw, int axis )
	{
		if ( count <= 1 || paramIdx < 0 || paramIdx >= poseParams.Length )
			return 0;
		var t = MathF.Abs( end - start ) > 1e-6f ? Math.Clamp( (0f - start) / (end - start), 0f, 1f ) : 0f;
		return Math.Clamp( (int)MathF.Round( t * (count - 1) ), 0, count - 1 );
	}

	private static SourceModelSequenceData.BlendAxis BuildBlendAxis( PoseParam param, int count, float start, float end, byte[] data, ushort poseKeyRaw, int axis, int gx )
	{
		var positions = new float[count];
		var hasPoseKeys = false;
		if ( poseKeyRaw != 0 )
		{
			var pkOfs = FixOffset( poseKeyRaw ) + axis * gx * 4;
			if ( pkOfs + count * 4 <= data.Length )
			{
				hasPoseKeys = true;
				for ( var i = 0; i < count; i++ )
				{
					var v = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( pkOfs + i * 4 ) );
					if ( !float.IsFinite( v ) ) { hasPoseKeys = false; break; }
					positions[i] = v;
				}
			}
		}

		if ( !hasPoseKeys )
		{
			for ( var i = 0; i < count; i++ )
				positions[i] = count > 1 ? float.Lerp( start, end, i / (float)(count - 1) ) : start;
		}

		return new SourceModelSequenceData.BlendAxis
		{
			Parameter = param.Name,
			Min = param.Start,
			Max = param.End,
			Loop = param.Loop,
			Positions = positions,
		};
	}

	private static string FindOrAddMask( List<(string Name, float[] Weights)> masks, float[] weights )
	{
		for ( var i = 0; i < masks.Count; i++ )
		{
			var existing = masks[i].Weights;
			if ( existing.Length != weights.Length ) continue;
			var same = true;
			for ( var b = 0; b < weights.Length; b++ )
			{
				if ( MathF.Abs( existing[b] - weights[b] ) > 0.005f ) { same = false; break; }
			}
			if ( same ) return masks[i].Name;
		}
		var name = $"weights/{masks.Count}";
		masks.Add( (name, weights) );
		return name;
	}

	/// <summary>Extracts total root motion vector &amp; ground speed from mstudioframemovement_t if present.</summary>
	private static (Vector3 Movement, float GroundSpeed) ReadMovementSummary( byte[] data, int animOfs, int animFlags, int numFrames, float fps )
	{
		if ( (animFlags & AnimFrameMovement) == 0 || numFrames <= 1 || fps <= 0f )
			return default;

		var fmRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x0E ) );
		if ( fmRaw == 0 )
			return default;

		var fmOfs = animOfs + FixOffset( fmRaw );
		if ( fmOfs + 24 > data.Length )
			return default;

		var sx = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( fmOfs + 0 ) );
		var sy = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( fmOfs + 4 ) );
		var sz = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( fmOfs + 8 ) );
		var sectionFrames = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( fmOfs + 16 ) );
		if ( sectionFrames <= 0 || !float.IsFinite( sx ) || !float.IsFinite( sy ) || !float.IsFinite( sz ) )
			return default;

		var lastFrame = numFrames - 1;
		var secIdx = lastFrame / sectionFrames;
		var localFrame = lastFrame % sectionFrames;
		var secPtrOfs = fmOfs + 20 + secIdx * 2;
		if ( secPtrOfs + 2 > data.Length )
			return default;

		var secRel = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( secPtrOfs ) );
		if ( secRel == 0 )
			return default;

		var secOfs = fmOfs + FixOffset( secRel );
		if ( secOfs + 8 > data.Length )
			return default;

		var vx = SampleFrameMovementAxis( data, secOfs, 0, localFrame, sx );
		var vy = SampleFrameMovementAxis( data, secOfs, 1, localFrame, sy );
		var vz = SampleFrameMovementAxis( data, secOfs, 2, localFrame, sz );
		var move = new Vector3( vx, vy, vz );
		if ( !float.IsFinite( move.x ) || !float.IsFinite( move.y ) || !float.IsFinite( move.z ) )
			return default;

		var duration = (numFrames - 1) / fps;
		var groundSpeed = duration > 1e-4f ? new Vector2( move.x, move.y ).Length / duration : 0f;
		return (move, groundSpeed);
	}

	private static float SampleFrameMovementAxis( byte[] data, int secOfs, int axis, int frame, float scale )
	{
		var trackRel = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( secOfs + axis * 2 ) );
		if ( trackRel == 0 )
			return 0f;
		return ExtractAnimValue( data, secOfs + trackRel, frame, scale );
	}

	/// <summary>Decodes all frames of one Apex R5 RLE animation into parent-space bone transforms in model bone order.</summary>
	private static MdlFile.BakedClip DecodeAnimFrames(
		ApexAssets assets,
		ApexAssets.AnimSeqRecord seqRec,
		int animOfs,
		int animFlags,
		int numFrames,
		ulong asqdGuid,
		bool isV19_1,
		int flagWidth,
		RigBone[] rigBones,
		Transform[] modelBind,
		int[] modelToRig )
	{
		var data = seqRec.Data;
		var modelBoneCount = modelBind.Length;
		var rigBoneCount = rigBones.Length;
		var isDelta = (animFlags & AnimDelta) != 0;

		var frames = new Transform[numFrames][];

		// Base poses per rig bone.
		var basePos = new Vector3[rigBoneCount];
		var baseQuat = new Rotation[rigBoneCount];
		var baseRot = new Vector3[rigBoneCount];
		var baseScale = new Vector3[rigBoneCount];
		if ( isDelta )
		{
			for ( var i = 0; i < rigBoneCount; i++ )
			{
				basePos[i] = Vector3.Zero;
				baseQuat[i] = Rotation.Identity;
				baseRot[i] = Vector3.Zero;
				baseScale[i] = Vector3.One;
			}
		}
		else
		{
			for ( var i = 0; i < rigBoneCount; i++ )
			{
				basePos[i] = rigBones[i].Pos;
				baseQuat[i] = rigBones[i].Quat;
				baseRot[i] = rigBones[i].RotEuler;
				baseScale[i] = rigBones[i].Scale;
			}
		}

		// If animation has no valid RLE track data, emit constant base/zero frames.
		var canDecode = (animFlags & AnimValid) != 0 && (animFlags & AnimDatapoint) == 0;
		byte[] animData = null;
		byte[] extraData = null;
		var sectionIndexOfs = 0;
		var sectionStallFrames = 0;
		var sectionFrames = 0;
		var animBaseOffset = 0;

		if ( canDecode )
		{
			if ( isV19_1 )
			{
				animData = asqdGuid != 0 ? assets.GetAnimSeqData( asqdGuid ) : null;
				if ( animData is null )
					canDecode = false;
				var secIdxRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x2A ) );
				sectionIndexOfs = secIdxRaw != 0 ? animOfs + FixOffset( secIdxRaw ) : 0;
				sectionStallFrames = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x2C ) );
				sectionFrames = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x2E ) );
			}
			else
			{
				animData = data;
				animBaseOffset = animOfs + BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( animOfs + 0x10 ) );
				var secIdxRaw = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x22 ) );
				sectionIndexOfs = secIdxRaw != 0 ? animOfs + FixOffset( secIdxRaw ) : 0;
				sectionStallFrames = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x24 ) );
				sectionFrames = BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( animOfs + 0x26 ) );
			}

			if ( canDecode && sectionFrames > 0 && seqRec.DataExtraSize > 0 )
				extraData = assets.ReadAnimSeqExtra( seqRec );
		}

		if ( !canDecode )
		{
			for ( var f = 0; f < numFrames; f++ )
			{
				var pose = new Transform[modelBoneCount];
				for ( var mb = 0; mb < modelBoneCount; mb++ )
					pose[mb] = isDelta ? Transform.Zero : modelBind[mb];
				frames[f] = pose;
			}
			return new MdlFile.BakedClip( frames );
		}

		var boneFlagBytes = (((flagWidth * rigBoneCount + 7) / 8) + 1) & ~1;
		var rigPose = new Transform[rigBoneCount];

		for ( var f = 0; f < numFrames; f++ )
		{
			var localFrame = f;
			byte[] buf;
			int secStart;

			if ( isV19_1 )
			{
				ResolveSectionV19_1( animData, extraData, data, sectionIndexOfs, sectionStallFrames, sectionFrames,
					ref localFrame, out buf, out secStart );
			}
			else
			{
				ResolveSectionV16( data, extraData, animOfs, animBaseOffset, sectionIndexOfs, sectionStallFrames, sectionFrames,
					ref localFrame, out buf, out secStart );
			}

			if ( buf is null || secStart < 0 || secStart + boneFlagBytes > buf.Length )
			{
				for ( var rb = 0; rb < rigBoneCount; rb++ )
					rigPose[rb] = new Transform( basePos[rb], baseQuat[rb], baseScale[rb] );
			}
			else
			{
				var panimOfs = secStart + boneFlagBytes;
				var flagBitOfs = 0;

				for ( var rb = 0; rb < rigBoneCount; rb++ )
				{
					var pos = basePos[rb];
					var q = baseQuat[rb];
					var scl = baseScale[rb];

					var boneFlags = ReadBoneFlags( buf, secStart, rb, flagWidth, flagBitOfs );
					flagBitOfs += flagWidth;

					if ( (boneFlags & BoneFlagData) != 0 && panimOfs + 2 <= buf.Length )
					{
						var rleHdr = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( panimOfs ) );
						var rleSize = rleHdr & 0x1FFF;
						var rleFlags = (rleHdr >> 13) & 0x07;
						var dataOfs = panimOfs + 2;

						if ( (boneFlags & BoneFlagPos) != 0 )
							CalcBonePosition( buf, dataOfs, rleFlags, localFrame, ref pos );

						var posBytes = (boneFlags & BoneFlagPos) != 0 ? ((rleFlags & RleAnimPos) != 0 ? 8 : 6) : 0;

						if ( (boneFlags & BoneFlagRot) != 0 )
							CalcBoneQuaternion( buf, dataOfs + posBytes, rleFlags, localFrame, baseRot[rb], ref q );

						var rotBytes = (boneFlags & BoneFlagRot) != 0 ? ((rleFlags & RleAnimRot) != 0 ? 4 : 8) : 0;

						if ( (boneFlags & BoneFlagScale) != 0 )
							CalcBoneScale( buf, dataOfs + posBytes + rotBytes, rleFlags, localFrame, ref scl );

						panimOfs += rleSize > 0 ? rleSize : 2;
					}

					if ( !float.IsFinite( pos.x ) || !float.IsFinite( pos.y ) || !float.IsFinite( pos.z ) )
						pos = basePos[rb];
					if ( !float.IsFinite( q.x ) || !float.IsFinite( q.y ) || !float.IsFinite( q.z ) || !float.IsFinite( q.w ) )
						q = baseQuat[rb];
					var uniformScale = float.IsFinite( scl.x ) && scl.x > 0.001f && scl.x < 100f ? scl.x : 1f;
					rigPose[rb] = new Transform( pos, q, isDelta ? 1f : uniformScale );
				}
			}

			var pose = new Transform[modelBoneCount];
			for ( var mb = 0; mb < modelBoneCount; mb++ )
			{
				var rb = modelToRig[mb];
				pose[mb] = rb >= 0 ? rigPose[rb] : isDelta ? Transform.Zero : modelBind[mb];
			}
			frames[f] = pose;
		}

		return new MdlFile.BakedClip( frames );
	}

	private static void ResolveSectionV19_1(
		byte[] animData,
		byte[] extraData,
		byte[] seqData,
		int sectionIndexOfs,
		int sectionStallFrames,
		int sectionFrames,
		ref int localFrame,
		out byte[] buf,
		out int offset )
	{
		buf = animData;
		offset = 0;
		if ( sectionFrames <= 0 || sectionIndexOfs <= 0 )
			return;

		if ( localFrame < sectionStallFrames )
			return;

		var sectionBase = (localFrame - sectionStallFrames) / sectionFrames;
		var frameOffset = sectionStallFrames + sectionBase * sectionFrames;
		localFrame -= frameOffset;

		var entryOfs = sectionIndexOfs + sectionBase * 4;
		if ( entryOfs + 4 > seqData.Length )
			return;

		var rawIdx = BinaryPrimitives.ReadInt32LittleEndian( seqData.AsSpan( entryOfs ) );
		if ( rawIdx < 0 )
		{
			var extOfs = ~rawIdx;
			if ( extraData is not null && extOfs < extraData.Length )
			{
				buf = extraData;
				offset = extOfs;
				return;
			}
			// Stall on last frame of stall section if external section is unavailable.
			offset = 0;
			localFrame = Math.Max( 0, sectionStallFrames - 1 );
			return;
		}

		offset = rawIdx;
	}

	private static void ResolveSectionV16(
		byte[] seqData,
		byte[] extraData,
		int animOfs,
		int animBaseOffset,
		int sectionIndexOfs,
		int sectionStallFrames,
		int sectionFrames,
		ref int localFrame,
		out byte[] buf,
		out int offset )
	{
		buf = seqData;
		offset = animBaseOffset;
		if ( sectionFrames <= 0 || sectionIndexOfs <= 0 )
			return;

		int section;
		if ( localFrame >= sectionStallFrames )
		{
			var sectionBase = (localFrame - sectionStallFrames) / sectionFrames;
			section = sectionBase + 1;
			localFrame -= sectionStallFrames + sectionBase * sectionFrames;
		}
		else
		{
			section = 0;
		}

		var entryOfs = sectionIndexOfs + section * 4;
		if ( entryOfs + 4 > seqData.Length )
			return;

		var rawIdx = BinaryPrimitives.ReadInt32LittleEndian( seqData.AsSpan( entryOfs ) );
		if ( rawIdx < 0 )
		{
			var extOfs = ~rawIdx;
			if ( extraData is not null && extOfs < extraData.Length )
			{
				buf = extraData;
				offset = extOfs;
				return;
			}
			if ( sectionIndexOfs + 4 <= seqData.Length )
				offset = animOfs + BinaryPrimitives.ReadInt32LittleEndian( seqData.AsSpan( sectionIndexOfs ) );
			localFrame = Math.Max( 0, sectionStallFrames - 1 );
			return;
		}

		offset = animOfs + rawIdx;
	}

	private static int ReadBoneFlags( byte[] buf, int secStart, int boneIndex, int flagWidth, int flagBitOfs )
	{
		if ( flagWidth == 6 )
		{
			var byteIdx = secStart + (flagBitOfs >> 3);
			int lo = byteIdx < buf.Length ? buf[byteIdx] : 0;
			int hi = byteIdx + 1 < buf.Length ? buf[byteIdx + 1] : 0;
			return ((lo | (hi << 8)) >> (flagBitOfs & 7)) & 0x3F;
		}
		var bIdx = secStart + (boneIndex >> 1);
		if ( bIdx >= buf.Length ) return 0;
		return (buf[bIdx] >> (4 * (boneIndex & 1))) & 0x0F;
	}

	private static void CalcBonePosition( byte[] buf, int dataOfs, int rleFlags, int frame, ref Vector3 pos )
	{
		if ( (rleFlags & RleAnimPos) == 0 )
		{
			if ( dataOfs + 6 <= buf.Length )
				pos = ReadVector48( buf.AsSpan( dataOfs, 6 ) );
			return;
		}

		if ( dataOfs + 8 > buf.Length )
			return;

		var scale = BinaryPrimitives.ReadSingleLittleEndian( buf.AsSpan( dataOfs ) );
		var vpOfs = dataOfs + 4;
		var vpRaw = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( vpOfs ) );
		var vpOffset = vpRaw & 0x1FFF;
		var vpFlags = (vpRaw >> 13) & 0x07;
		var idx1 = buf[vpOfs + 2];
		var idx2 = buf[vpOfs + 3];

		var trackBase = vpOfs + vpOffset;
		if ( (vpFlags & 4) != 0 ) pos.x += ExtractAnimValue( buf, trackBase, frame, scale );
		if ( (vpFlags & 2) != 0 ) pos.y += ExtractAnimValue( buf, trackBase + idx1 * 2, frame, scale );
		if ( (vpFlags & 1) != 0 ) pos.z += ExtractAnimValue( buf, trackBase + idx2 * 2, frame, scale );
	}

	private static void CalcBoneQuaternion( byte[] buf, int rotOfs, int rleFlags, int frame, Vector3 baseRot, ref Rotation q )
	{
		if ( (rleFlags & RleAnimRot) == 0 )
		{
			if ( rotOfs + 8 <= buf.Length )
				q = ReadQuaternion64( buf.AsSpan( rotOfs, 8 ) );
			return;
		}

		if ( rotOfs + 4 > buf.Length )
			return;

		var vpRaw = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( rotOfs ) );
		var vpOffset = vpRaw & 0x1FFF;
		var vpFlags = (vpRaw >> 13) & 0x07;
		var idx1 = buf[rotOfs + 2];
		var idx2 = buf[rotOfs + 3];

		var trackBase = rotOfs + vpOffset;
		var ax = (vpFlags & 4) != 0 ? ExtractAnimValue( buf, trackBase, frame, FixedRotScale ) : baseRot.x;
		var ay = (vpFlags & 2) != 0 ? ExtractAnimValue( buf, trackBase + idx1 * 2, frame, FixedRotScale ) : baseRot.y;
		var az = (vpFlags & 1) != 0 ? ExtractAnimValue( buf, trackBase + idx2 * 2, frame, FixedRotScale ) : baseRot.z;
		q = MdlFile.AngleQuaternion( ax, ay, az ).Normal;
	}

	private static void CalcBoneScale( byte[] buf, int scaleOfs, int rleFlags, int frame, ref Vector3 scale )
	{
		if ( (rleFlags & RleAnimScale) == 0 )
		{
			if ( scaleOfs + 6 <= buf.Length )
				scale = ReadVector48( buf.AsSpan( scaleOfs, 6 ) );
			return;
		}

		if ( scaleOfs + 4 > buf.Length )
			return;

		var vpRaw = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( scaleOfs ) );
		var vpOffset = vpRaw & 0x1FFF;
		var vpFlags = (vpRaw >> 13) & 0x07;
		var idx1 = buf[scaleOfs + 2];
		var idx2 = buf[scaleOfs + 3];

		var trackBase = scaleOfs + vpOffset;
		if ( (vpFlags & 4) != 0 ) scale.x += ExtractAnimValue( buf, trackBase, frame, FixedScaleScale );
		if ( (vpFlags & 2) != 0 ) scale.y += ExtractAnimValue( buf, trackBase + idx1 * 2, frame, FixedScaleScale );
		if ( (vpFlags & 1) != 0 ) scale.z += ExtractAnimValue( buf, trackBase + idx2 * 2, frame, FixedScaleScale );
	}

	private static int GetAnimValueAdvanceBytes( int valid, int total )
	{
		var idx = valid * 3;
		if ( idx + 2 >= AnimSeekLut.Length )
			return 2;
		var words = AnimSeekLut[idx] + ((AnimSeekLut[idx + 1] + total * AnimSeekLut[idx + 2]) >> 4);
		return Math.Max( 1, words ) * 2;
	}

	private static float ExtractAnimValue( byte[] buf, int ofs, int frame, float scale )
	{
		if ( ofs < 0 || ofs + 2 > buf.Length )
			return 0f;

		var k = frame;
		var guard = 0;
		while ( guard++ < 4096 )
		{
			if ( ofs + 2 > buf.Length )
				return 0f;
			int valid = buf[ofs];
			int total = buf[ofs + 1];
			if ( total == 0 )
				return 0f;
			if ( total > k )
				break;
			k -= total;
			ofs += GetAnimValueAdvanceBytes( valid, total );
		}

		if ( ofs + 2 > buf.Length )
			return 0f;

		int vValid = buf[ofs];
		int vTotal = buf[ofs + 1];

		if ( vValid == 0 )
		{
			var valOfs = ofs + (k + 1) * 2;
			if ( valOfs + 2 > buf.Length ) return 0f;
			return BinaryPrimitives.ReadInt16LittleEndian( buf.AsSpan( valOfs ) ) * scale;
		}

		if ( vValid == 1 )
		{
			if ( ofs + 4 > buf.Length ) return 0f;
			int value = BinaryPrimitives.ReadInt16LittleEndian( buf.AsSpan( ofs + 2 ) );
			if ( k > 0 )
			{
				var deltaOfs = ofs + 4 + (k - 1);
				if ( deltaOfs < buf.Length )
					value += (sbyte)buf[deltaOfs];
			}
			return value * scale;
		}

		// Polynomial curve + optional packed 2-bit / 4-bit per-frame residual.
		if ( ofs + 4 > buf.Length )
			return 0f;

		var bitLutIdx = (vValid - 2) / 6;
		var numPolyTerms = (vValid - 2) % 6;
		float acc = BinaryPrimitives.ReadInt16LittleEndian( buf.AsSpan( ofs + 2 ) );

		var cycle = vTotal > 1 ? k / (float)(vTotal - 1) : 0f;
		var pow = 1f;
		for ( var i = 0; i < numPolyTerms; i++ )
		{
			var termOfs = ofs + (i + 2) * 2;
			if ( termOfs + 2 > buf.Length ) break;
			pow *= cycle;
			acc += BinaryPrimitives.ReadInt16LittleEndian( buf.AsSpan( termOfs ) ) * pow;
		}

		if ( bitLutIdx > 0 && bitLutIdx < FrameBitCountLut.Length )
		{
			var bitsBaseOfs = ofs + (numPolyTerms + 2) * 2;
			acc -= FrameValOffsetLut[bitLutIdx];
			int maskBits = FrameBitCountLut[bitLutIdx];
			var mask = (1 << maskBits) - 1;
			var bitOffsetTotal = k * maskBits;
			var wordOfs = bitsBaseOfs + (bitOffsetTotal >> 4) * 2;
			if ( wordOfs + 2 <= buf.Length )
			{
				int word = BinaryPrimitives.ReadInt16LittleEndian( buf.AsSpan( wordOfs ) );
				acc += 2f * (mask & (word >> (bitOffsetTotal & 15)));
			}
		}

		return acc * scale;
	}
}
