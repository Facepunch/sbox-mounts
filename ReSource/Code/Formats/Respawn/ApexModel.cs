using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Respawn.Oodle;

namespace Respawn;

/// <summary>
/// Parses Apex Legends' RMDL (studiohdr v16–v21) + VG rev4 hardware vertex groups and builds a s&amp;box <see cref="Model"/>.
/// </summary>
internal static class ApexModelBuilder
{
	private const int StudioHdrStaticProp = 0x10;
	private const int StudioHdrUsesExtraBoneWeights = 0x4000;
	private static readonly Rotation RespawnUpright = Rotation.LookAt( Vector3.Left, Vector3.Forward );
	private const ulong VertColor = 0x10;
	private const ulong VertBlendIndices = 0x1000;
	private const ulong VertBlendWeightsPacked = 0x4000;
	private const ulong VertTexCoord0 = 0x0F000000UL;

	[StructLayout( LayoutKind.Sequential )]
	private struct SkinnedVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord, Vector2 texcoord2, Color32 color, Color32 blendIndices, Color32 blendWeights )
	{
		[VertexLayout.Position]
		public Vector3 position = position;

		[VertexLayout.Normal]
		public Vector3 normal = normal;

		[VertexLayout.Tangent]
		public Vector4 tangent = tangent;

		[VertexLayout.TexCoord( 0 )]
		public Vector2 texcoord = texcoord;

		[VertexLayout.TexCoord( 1 )]
		public Vector2 texcoord2 = texcoord2;

		[VertexLayout.Color]
		public Color32 color = color;

		[VertexLayout.BlendIndices]
		public Color32 blendIndices = blendIndices;

		[VertexLayout.BlendWeight]
		public Color32 blendWeights = blendWeights;
	}

	[StructLayout( LayoutKind.Sequential )]
	internal struct RigidVertex( Vector3 position, Vector3 normal, Vector4 tangent, Vector2 texcoord, Vector2 texcoord2, Color32 color )
	{
		[VertexLayout.Position]
		public Vector3 position = position;

		[VertexLayout.Normal]
		public Vector3 normal = normal;

		[VertexLayout.Tangent]
		public Vector4 tangent = tangent;

		[VertexLayout.TexCoord( 0 )]
		public Vector2 texcoord = texcoord;

		[VertexLayout.TexCoord( 1 )]
		public Vector2 texcoord2 = texcoord2;

		[VertexLayout.Color]
		public Color32 color = color;
	}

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

	private static Vector3 UnpackVector64( ulong packed )
	{
		const float Scale = 0.0009765625f; // 1 / 1024
		var x = (packed & 0x1FFFFFUL) * Scale - 1024f;
		var y = ((packed >> 21) & 0x1FFFFFUL) * Scale - 1024f;
		var z = ((packed >> 42) & 0x3FFFFFUL) * Scale - 2048f;
		return new Vector3( x, y, z );
	}

	/// <summary>
	/// Unpacks Respawn's 32-bit packed normal + tangent (dropped dominant axis + two 9-bit components + 10-bit Frisvad basis angle + bit-31 binormal sign).
	/// </summary>
	private static (Vector3 Normal, Vector4 Tangent) UnpackNormal32( uint packed )
	{
		var sign = ((packed >> 28) & 1) != 0;
		var val1 = sign ? -255f : 255f;
		var val2 = ((packed >> 19) & 0x1FF) - 256f;
		var val3 = ((packed >> 10) & 0x1FF) - 256f;

		var idx1 = (int)((packed >> 29) & 3);
		if ( idx1 > 2 ) idx1 = 2;
		var idx2 = (int)((0x124u >> (2 * idx1 + 2)) & 3);
		var idx3 = (int)((0x124u >> (2 * idx1 + 4)) & 3);

		var invLen = 1f / MathF.Sqrt( 255f * 255f + val2 * val2 + val3 * val3 );
		float nx = 0, ny = 0, nz = 0;
		SetAxis( idx1, val1 * invLen, ref nx, ref ny, ref nz );
		SetAxis( idx2, val2 * invLen, ref nx, ref ny, ref nz );
		SetAxis( idx3, val3 * invLen, ref nx, ref ny, ref nz );
		var normal = new Vector3( nx, ny, nz );

		Vector3 a, b;
		if ( nz < -0.999899983f )
		{
			a = new Vector3( 0, -1, 0 );
			b = new Vector3( -1, 0, 0 );
		}
		else
		{
			var v1 = -1f / (1f + nz);
			var v2 = v1 * (nx * ny);
			var v3 = v1 * (nx * nx) + 1f;
			var v4 = v1 * (ny * ny) + 1f;
			a = new Vector3( v3, v2, -nx );
			b = new Vector3( v2, v4, -ny );
		}

		var angle = (packed & 0x3FF) * 0.00614192151f;
		var (sinA, cosA) = MathF.SinCos( angle );
		var t = (a * cosA + b * sinA).Normal;
		var binormSign = (packed >> 31) != 0 ? -1f : 1f;
		return (normal, new Vector4( t.x, t.y, t.z, binormSign ));

		static void SetAxis( int idx, float val, ref float x, ref float y, ref float z )
		{
			if ( idx == 0 ) x = val;
			else if ( idx == 1 ) y = val;
			else z = val;
		}
	}

	private static Transform[] ComputeModelSpaceBones( ApexAnimations.RigBone[] bones, Rotation? rootRotation = null )
	{
		var transforms = new Transform[bones.Length];
		var state = new byte[bones.Length];
		var stack = new Stack<int>();

		for ( var i = 0; i < bones.Length; i++ )
		{
			var cur = i;
			while ( cur >= 0 && cur < bones.Length && state[cur] != 2 )
			{
				if ( state[cur] == 1 ) break; // cycle guard
				state[cur] = 1;
				stack.Push( cur );
				cur = bones[cur].Parent;
			}
			while ( stack.TryPop( out cur ) )
			{
				var bone = bones[cur];
				var local = new Transform( bone.Pos, bone.Quat );
				if ( bone.Parent >= 0 && bone.Parent < bones.Length && state[bone.Parent] == 2 )
					transforms[cur] = transforms[bone.Parent].ToWorld( local );
				else if ( rootRotation is { } rot )
					transforms[cur] = new Transform( rot * local.Position, (rot * local.Rotation).Normal );
				else
					transforms[cur] = local;
				state[cur] = 2;
			}
		}

		return transforms;
	}

	private static int[] ComputeTopologicalOrder( ApexAnimations.RigBone[] bones )
	{
		var order = new List<int>( bones.Length );
		var state = new byte[bones.Length];
		var stack = new Stack<int>();

		for ( var i = 0; i < bones.Length; i++ )
		{
			if ( state[i] == 2 ) continue;
			var cur = i;
			while ( cur >= 0 && cur < bones.Length && state[cur] == 0 )
			{
				state[cur] = 1;
				stack.Push( cur );
				cur = bones[cur].Parent;
			}
			while ( stack.TryPop( out cur ) )
			{
				if ( state[cur] != 2 )
				{
					state[cur] = 2;
					order.Add( cur );
				}
			}
		}

		return order.ToArray();
	}

	private static void AddAttachments( ModelBuilder builder, byte[] hdr, ApexAnimations.RigBone[] bones )
	{
		if ( hdr.Length < 0x86 || bones.Length == 0 )
			return;
		int count = hdr[0x83];
		var rel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x84 ) );
		if ( count == 0 || rel == 0 )
			return;

		var baseOfs = FixOffset( rel );
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < count; i++ )
		{
			var ofs = baseOfs + i * 56;
			if ( ofs + 56 > hdr.Length ) break;
			var nameRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( ofs ) );
			var localBone = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( ofs + 2 ) );
			if ( localBone >= bones.Length ) continue;

			var name = nameRel != 0 ? ReadNullString( hdr, ofs + FixOffset( nameRel ) ) : "";
			if ( string.IsNullOrWhiteSpace( name ) || !used.Add( name ) )
				continue;

			// matrix3x4_t at +8 (3 rows x 4 floats)
			var m = hdr.AsSpan( ofs + 8, 48 );
			var m11 = BinaryPrimitives.ReadSingleLittleEndian( m[0..] );
			var m13 = BinaryPrimitives.ReadSingleLittleEndian( m[8..] );
			var m14 = BinaryPrimitives.ReadSingleLittleEndian( m[12..] );
			var m21 = BinaryPrimitives.ReadSingleLittleEndian( m[16..] );
			var m23 = BinaryPrimitives.ReadSingleLittleEndian( m[24..] );
			var m24 = BinaryPrimitives.ReadSingleLittleEndian( m[28..] );
			var m31 = BinaryPrimitives.ReadSingleLittleEndian( m[32..] );
			var m33 = BinaryPrimitives.ReadSingleLittleEndian( m[40..] );
			var m34 = BinaryPrimitives.ReadSingleLittleEndian( m[44..] );

			var forward = new Vector3( m11, m21, m31 );
			var up = new Vector3( m13, m23, m33 );
			var cross = Vector3.Cross( forward, up );
			var rot = float.IsFinite( cross.LengthSquared ) && cross.LengthSquared >= 1e-12f
				? Rotation.LookAt( forward, up ) : Rotation.Identity;
			var pos = new Vector3( m14, m24, m34 );
			if ( !float.IsFinite( pos.x ) || !float.IsFinite( pos.y ) || !float.IsFinite( pos.z ) )
				continue;

			builder.AddAttachment( name, pos, rot, bones[localBone].Name );
		}
	}

	private static void AddHitboxes( ModelBuilder builder, byte[] hdr, ApexAnimations.RigBone[] bones )
	{
		if ( hdr.Length < 0x38 || bones.Length == 0 )
			return;
		var setRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x34 ) );
		int setCount = hdr[0x36];
		if ( setCount == 0 || setRel == 0 )
			return;

		var setBase = FixOffset( setRel );
		var usedSets = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

		for ( var s = 0; s < setCount; s++ )
		{
			var sOfs = setBase + s * 6;
			if ( sOfs + 6 > hdr.Length ) break;
			var sNameRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( sOfs ) );
			var numBoxes = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( sOfs + 2 ) );
			var boxRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( sOfs + 4 ) );
			if ( numBoxes == 0 || boxRel == 0 )
				continue;

			var rawSetName = sNameRel != 0 ? ReadNullString( hdr, sOfs + FixOffset( sNameRel ) ) : "";
			var setName = string.IsNullOrWhiteSpace( rawSetName ) ? (s == 0 ? "default" : $"hitboxset_{s}") : rawSetName;
			for ( var n = 1; !usedSets.Add( setName ); n++ )
				setName = $"{rawSetName}_{n}";

			var set = builder.AddHitboxSet( setName );
			var boxBase = sOfs + FixOffset( boxRel );
			var usedBoxes = new HashSet<string>( StringComparer.OrdinalIgnoreCase );

			for ( var b = 0; b < numBoxes; b++ )
			{
				var bOfs = boxBase + b * 32;
				if ( bOfs + 32 > hdr.Length ) break;
				var bone = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( bOfs ) );
				var group = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( bOfs + 2 ) );
				if ( bone >= bones.Length ) continue;

				var bbMin = ReadVector3( hdr.AsSpan( bOfs + 4 ) );
				var bbMax = ReadVector3( hdr.AsSpan( bOfs + 16 ) );
				if ( !IsValidBounds( bbMin, bbMax ) ) continue;

				var bNameRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( bOfs + 28 ) );
				var rawBoxName = bNameRel != 0 ? ReadNullString( hdr, bOfs + FixOffset( bNameRel ) ) : "";
				var boxName = string.IsNullOrWhiteSpace( rawBoxName ) ? $"hitbox_{b}" : rawBoxName;
				for ( var n = 1; !usedBoxes.Add( boxName ); n++ )
					boxName = $"{rawBoxName}_{n}";

				var target = set.AddBox( boxName, bones[bone].Name, new BBox( bbMin, bbMax ) )
					.AddTag( $"hitgroup_{group}" );
				var tag = group switch
				{
					0 => "generic",
					1 => "head",
					2 => "chest",
					3 => "stomach",
					4 => "left_arm",
					5 => "right_arm",
					6 => "left_leg",
					7 => "right_leg",
					10 => "gear",
					_ => null
				};
				if ( tag is not null )
					target.AddTag( tag );
			}
		}
	}

	internal readonly record struct HlodSubmesh( int MatSlot, RigidVertex[] Vertices, int[] Indices );

	/// <summary>
	/// Compact coarsest-LOD CPU geometry + skin material table captured once per unique static prop model
	/// so <see cref="R5.ApexStaticPropLoader"/> can merge distant props per 4096u cell into single HLOD meshes.
	/// </summary>
	internal sealed class HlodSource
	{
		public required HlodSubmesh[] Submeshes { get; init; }
		public required Material[] DefaultMaterials { get; init; }
		public Material[][] SkinMaterials { get; init; }
		public int TotalTriangles { get; init; }

		public Material ResolveMaterial( int skin, int slot )
		{
			if ( skin > 0 && SkinMaterials is not null && skin < SkinMaterials.Length )
			{
				var row = SkinMaterials[skin];
				if ( row is not null && (uint)slot < (uint)row.Length && row[slot] is { } skinMat )
					return skinMat;
			}
			return (uint)slot < (uint)DefaultMaterials.Length ? DefaultMaterials[slot] : null;
		}
	}

	private const int MaxHlodSourceTriangles = 450;

	public static Model Build( ApexAssets assets, ApexAssets.ModelRecord record, string resourceName, RespawnGameMount host = null, bool fastMapProp = false, bool disableFog = false, float worldUvScale = 1f, Model animationSource = null )
		=> Build( assets, record, resourceName, out _, host, fastMapProp, disableFog, worldUvScale, captureHlod: false, animationSource: animationSource );

	/// <summary>
	/// Caps material-group skin families on weapon and real Legend models to base Skin 0 only,
	/// while preserving Firing Range color Dummies (Skin 0..6), Shadow Royale (Skin 0..2), and all world/loot/prop skins.
	/// </summary>
	private static int MaxAllowedSkinFamilies( string modelPath )
	{
		if ( string.IsNullOrEmpty( modelPath ) )
			return int.MaxValue;
		var n = ApexAssets.NormalizeModelPath( modelPath );

		// Allowed multi-skin special characters: 7 Firing Range color Dummies + Shadow Royale gamemode skin.
		if ( n.EndsWith( "/dummy_v20_base_w.rmdl", StringComparison.OrdinalIgnoreCase )
			|| n.EndsWith( "/dummy_v20_base_v.rmdl", StringComparison.OrdinalIgnoreCase ) )
			return 7;
		if ( n.EndsWith( "/pilot_heavy_revenant_legacy.rmdl", StringComparison.OrdinalIgnoreCase ) )
			return 3;

		// Loot / pickup models (EVO shields, helmets, optics, attachments) keep their tier material groups.
		if ( n.Contains( "/loot/", StringComparison.OrdinalIgnoreCase )
			|| n.Contains( "w_loot_", StringComparison.OrdinalIgnoreCase ) )
			return int.MaxValue;

		// Strip cosmetic recolor skin families from all playable weapons, arms, and real Legends.
		if ( n.StartsWith( "mdl/techart/mshop/weapons/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/techart/mshop/characters/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/weapons/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/weapons_r5/", StringComparison.OrdinalIgnoreCase )
			|| n.StartsWith( "mdl/humans/", StringComparison.OrdinalIgnoreCase ) )
			return 1;

		return int.MaxValue;
	}

	public static Model Build( ApexAssets assets, ApexAssets.ModelRecord record, string resourceName, out HlodSource hlodSource, RespawnGameMount host = null, bool fastMapProp = false, bool disableFog = false, float worldUvScale = 1f, bool captureHlod = false, Model animationSource = null )
	{
		hlodSource = null;
		if ( record is null || ApexAssets.IsBlacklistedModelPath( record.Name ) || ApexAssets.IsBlacklistedModelPath( resourceName ) )
			return null;
		var hdr = record.StudioHdr;
		if ( hdr is null || hdr.Length < 0xDC )
			return null;

		var streamingData = assets.ReadModelStreamingData( record );
		if ( streamingData is null || streamingData.Length == 0 )
			return null;

		var flags = BinaryPrimitives.ReadInt32LittleEndian( hdr );
		var isStaticProp = (flags & StudioHdrStaticProp) != 0;
		var usesExtraWeights = (flags & StudioHdrUsesExtraBoneWeights) != 0;

		// Materials & skins (note: textureindex and skinindex are direct offsets, NOT FIX_OFFSET).
		var numTextures = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x90 ) );
		var textureIndex = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x92 ) );
		var numSkinRef = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x94 ) );
		var numSkinFamilies = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x96 ) );
		var skinIndex = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x98 ) );

		var materialGuids = new ulong[numTextures];
		for ( var i = 0; i < numTextures && textureIndex + (i + 1) * 8 <= hdr.Length; i++ )
			materialGuids[i] = BinaryPrimitives.ReadUInt64LittleEndian( hdr.AsSpan( textureIndex + i * 8 ) );

		// Bone remap table (u16[] for 1024-bone models, offset relative to 0xB0).
		var boneStateRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xB0 ) );
		var boneStateCount = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xB2 ) );
		var boneMap = new ushort[boneStateCount];
		if ( boneStateCount > 0 && boneStateRel != 0 )
		{
			var boneStateOfs = 0xB0 + FixOffset( boneStateRel );
			for ( var i = 0; i < boneStateCount && boneStateOfs + (i + 1) * 2 <= hdr.Length; i++ )
				boneMap[i] = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( boneStateOfs + i * 2 ) );
		}

		// Bones. Animated Respawn models store their bind pose Y-up (Maya); rotate into Source Z-up.
		var bones = ApexAnimations.ParseRigBones( hdr );
		// Static map props and rigid static props never animate; keeping them unskinned lets Borealis render them
		// via GPU-driven static batching instead of dispatching skinning_cs per prop model (which overflows the 16 MiB pass constant region).
		var useSkinning = !fastMapProp && !(isStaticProp && bones.Length <= 1) && bones.Length > 0 && bones.Length <= 255;
		Rotation? upright = !isStaticProp && bones.Length > 0 ? RespawnUpright : null;
		var modelBones = useSkinning ? ComputeModelSpaceBones( bones, upright ) : null;
		var boneBounds = useSkinning ? new BBox?[bones.Length] : null;

		// Bodyparts, HW groups, and LOD thresholds.
		var numBodyParts = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x9A ) );
		var bodyPartOfs = FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x9C ) ) );
		var groupHdrRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xC4 ) );
		var groupHdrCount = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xC6 ) );
		var lodRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xC8 ) );
		var lodCount = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xCA ) );

		if ( numBodyParts == 0 || groupHdrCount == 0 || lodCount == 0 )
			return null;

		var groupHdrOfs = 0xC4 + FixOffset( groupHdrRel );
		var lodThresholdsOfs = 0xC8 + FixOffset( lodRel );

		var builder = Model.Builder.WithName( resourceName );

		// Read raw Respawn LOD switch thresholds; apply scaled world-space distances after bounds are computed
		// so s&box center-distance LODs never drop large buildings/signs straight to lowest poly inside their own radius.
		var rawLodThresholds = new float[lodCount];
		for ( var l = 0; l < lodCount; l++ )
		{
			rawLodThresholds[l] = lodThresholdsOfs + (l + 1) * 4 <= hdr.Length
				? BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( lodThresholdsOfs + l * 4 ) )
				: l * 15f;
		}

		// Register bodygroup names and default slots.
		var bodyGroupNames = new string[numBodyParts];
		var usedBodyGroups = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var totalBodyChoices = 0;
		for ( var bp = 0; bp < numBodyParts; bp++ )
		{
			var bpOfs = bodyPartOfs + bp * 16;
			if ( bpOfs + 16 > hdr.Length ) break;
			var bpNameOfs = bpOfs + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( bpOfs ) ) );
			var rawName = ReadNullString( hdr, bpNameOfs );
			var name = string.IsNullOrWhiteSpace( rawName ) ? $"bodypart_{bp}" : rawName;
			for ( var s = 1; !usedBodyGroups.Add( name ); s++ )
				name = $"{rawName}_{s}";
			bodyGroupNames[bp] = name;
			var numModels = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( bpOfs + 8 ) );
			totalBodyChoices += Math.Max( 0, numModels );
		}

		// s&box supports up to 64 bodygroup choices; if exceeded, flatten to default meshes.
		var useBodyGroups = totalBodyChoices > 0 && totalBodyChoices <= 64;
		if ( useBodyGroups )
		{
			for ( var bp = 0; bp < numBodyParts; bp++ )
			{
				var bpOfs = bodyPartOfs + bp * 16;
				if ( bpOfs + 16 > hdr.Length ) break;
				var numModels = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( bpOfs + 8 ) );
				for ( var m = 0; m < numModels; m++ )
					builder.AddMesh( null, bodyGroupNames[bp], m );
			}
		}

		// Resolve default materials per material slot and track used slots in mesh order.
		var loadedMaterials = new Material[numTextures];
		var usedSlots = new List<int>();
		var usedSlotSet = new HashSet<int>();
		Material GetMaterial( int slot, bool trackUsed = false )
		{
			if ( slot < 0 || slot >= numTextures )
				return assets.SolidMaterial( "respawn/r5/materials/default.vmat" );
			if ( trackUsed && usedSlotSet.Add( slot ) )
				usedSlots.Add( slot );
			if ( loadedMaterials[slot] is { } existing )
				return existing;
			var guid = materialGuids[slot];
			var mat = guid != 0
				? assets.LoadMaterial( guid, $"respawn/r5/materials/{guid:X16}.vmat", preferredPak: record.PakIndex )
				: null;
			if ( (disableFog || MathF.Abs( worldUvScale - 1f ) > 1e-4f) && mat is not null && !assets.IsSkyboxOceanMaterial( mat ) )
			{
				var copy = mat.CreateCopy();
				if ( disableFog )
					copy.Set( "g_bFogEnabled", false );
				if ( MathF.Abs( worldUvScale - 1f ) > 1e-4f )
					copy.Set( "g_flR5WorldUvScale", worldUvScale );
				mat = copy;
			}
			return loadedMaterials[slot] = mat ?? assets.SolidMaterial( $"respawn/r5/materials/missing_{guid:X16}.vmat" );
		}

		var computedBounds = (BBox?)null;
		var tracePositions = new List<Vector3>();
		var traceIndices = new List<int>();
		var dynamicSubmeshes = !fastMapProp ? new List<(Vector3[] Positions, int[] Indices)>() : null;
		var lodCollision = new SortedDictionary<int, (List<Vector3> Positions, List<int> Indices)>();
		var wantHlod = captureHlod && fastMapProp && !useSkinning;
		var lodHlodSubmeshes = wantHlod ? new Dictionary<int, List<HlodSubmesh>>() : null;
		var addedAnyMesh = false;
		var maxAddedLod = 0;

		// Process each HW group (usually 1 group for LOD0..N, or separate groups per LOD).
		for ( var g = 0; g < groupHdrCount; g++ )
		{
			var ghOfs = groupHdrOfs + g * 16;
			if ( ghOfs + 16 > hdr.Length ) break;

			var dataOffset = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( ghOfs ) );
			var cmpSize = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( ghOfs + 4 ) );
			var dcmpSize = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( ghOfs + 8 ) );
			var compType = hdr[ghOfs + 12];

			if ( dcmpSize <= 0 || dataOffset < 0 )
				continue;

			byte[] groupBuf;
			if ( compType == 0 )
			{
				if ( dataOffset + dcmpSize > streamingData.Length ) continue;
				groupBuf = streamingData.AsSpan( dataOffset, dcmpSize ).ToArray();
			}
			else if ( compType == 3 )
			{
				if ( cmpSize <= 0 || dataOffset + cmpSize > streamingData.Length ) continue;
				groupBuf = OodleDecompressor.Decompress( streamingData.AsSpan( dataOffset, cmpSize ), dcmpSize );
			}
			else
			{
				continue;
			}

			if ( groupBuf.Length < 8 ) continue;
			var vgLodCount = groupBuf[1];
			var vgLodMap = groupBuf[3];
			var vgLodRel = BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( 4 ) );
			var vgLodsBase = 4 + (int)vgLodRel;

			var lodIdx = 0;
			for ( var lodLevel = 0; lodLevel < lodCount && lodIdx < vgLodCount; lodLevel++ )
			{
				if ( (vgLodMap & (1 << lodLevel)) == 0 )
					continue;

				var lodOfs = vgLodsBase + lodIdx * 8;
				lodIdx++;
				if ( lodOfs + 8 > groupBuf.Length ) break;

				var vgMeshCount = groupBuf[lodOfs];
				var vgMeshRel = BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( lodOfs + 4 ) );
				var vgMeshesBase = lodOfs + 4 + (int)vgMeshRel;

				for ( var bp = 0; bp < numBodyParts; bp++ )
				{
					var bpOfs = bodyPartOfs + bp * 16;
					if ( bpOfs + 16 > hdr.Length ) break;
					var mdlTableOfs = bpOfs + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( bpOfs + 2 ) ) );
					var numModels = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( bpOfs + 8 ) );

					for ( var mi = 0; mi < numModels; mi++ )
					{
						var mOfs = mdlTableOfs + mi * 10;
						if ( mOfs + 10 > hdr.Length ) break;
						var meshCountBase = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( mOfs + 4 ) );
						var meshTableOfs = mOfs + FixOffset( BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( mOfs + 8 ) ) );

						for ( var me = 0; me < meshCountBase; me++ )
						{
							var smOfs = meshTableOfs + me * 20;
							if ( smOfs + 20 > hdr.Length ) break;
							var matSlot = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( smOfs ) );
							var meshId = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( smOfs + 2 ) );
							if ( meshId >= vgMeshCount ) continue;

							var mhOfs = vgMeshesBase + meshId * 48;
							if ( mhOfs + 48 > groupBuf.Length ) continue;

							var meshFlags = BinaryPrimitives.ReadUInt64LittleEndian( groupBuf.AsSpan( mhOfs ) );
							if ( meshFlags == 0 ) continue;

							var vertCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 8 ) );
							var vertStride = (int)BinaryPrimitives.ReadUInt16LittleEndian( groupBuf.AsSpan( mhOfs + 12 ) );
							var indexRel = BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 16 ) );
							var indexCount = (int)(BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 20 ) ) & 0x0FFFFFFFu);
							var vertRel = BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 24 ) );
							var vertBufSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 28 ) );
							var extraWeightRel = BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 32 ) );
							var extraWeightSize = (int)BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( mhOfs + 36 ) );

							if ( vertCount <= 0 || vertStride <= 0 || indexCount < 3 )
								continue;

							var indexOfs = mhOfs + 16 + (int)indexRel;
							var vertOfs = mhOfs + 24 + (int)vertRel;
							var extraWeightOfs = extraWeightSize > 0 ? mhOfs + 32 + (int)extraWeightRel : -1;

							if ( indexOfs < 0 || indexOfs + indexCount * 2 > groupBuf.Length ) continue;
							if ( vertOfs < 0 || vertOfs + vertCount * vertStride > groupBuf.Length ) continue;
							if ( vertBufSize > 0 && vertOfs + vertBufSize > groupBuf.Length ) continue;

							var indices = new int[indexCount];
							for ( var idx = 0; idx < indexCount; idx++ )
							{
								var vi = BinaryPrimitives.ReadUInt16LittleEndian( groupBuf.AsSpan( indexOfs + idx * 2 ) );
								indices[idx] = vi < vertCount ? vi : 0;
							}
							// Swap triangle winding from Respawn CW to s&box CCW.
							for ( var idx = 0; idx + 2 < indices.Length; idx += 3 )
								(indices[idx + 1], indices[idx + 2]) = (indices[idx + 2], indices[idx + 1]);

							var posType = (int)(meshFlags & 3);
							var hasWeights = (meshFlags & (VertBlendIndices | VertBlendWeightsPacked)) != 0;
							var hasColor = (meshFlags & VertColor) != 0;
							var hasUv0 = (meshFlags & VertTexCoord0) != 0;

							var skinnedVerts = useSkinning ? new SkinnedVertex[vertCount] : null;
							var rigidVerts = useSkinning ? null : new RigidVertex[vertCount];
							BBox? meshBounds = null;

							for ( var v = 0; v < vertCount; v++ )
							{
								var vBase = vertOfs + v * vertStride;
								var cur = vBase;

								Vector3 pos;
								if ( posType == 1 )
								{
									pos = ReadVector3( groupBuf.AsSpan( cur ) );
									cur += 12;
								}
								else if ( posType == 2 )
								{
									pos = UnpackVector64( BinaryPrimitives.ReadUInt64LittleEndian( groupBuf.AsSpan( cur ) ) );
									cur += 8;
								}
								else if ( posType == 3 )
								{
									pos = Vector3.Zero;
									cur += 6;
								}
								else
								{
									pos = Vector3.Zero;
								}

								if ( !float.IsFinite( pos.x ) || !float.IsFinite( pos.y ) || !float.IsFinite( pos.z ) )
									pos = Vector3.Zero;

								var blendIdx = new Color32( 0, 0, 0, 0 );
								var blendWgt = new Color32( 255, 0, 0, 0 );
								if ( hasWeights )
								{
									if ( useSkinning )
										UnpackWeights( groupBuf, cur, extraWeightOfs, extraWeightSize, boneMap, bones.Length, usesExtraWeights, out blendIdx, out blendWgt );
									cur += 8;
								}

								var (normal, tangent) = UnpackNormal32( BinaryPrimitives.ReadUInt32LittleEndian( groupBuf.AsSpan( cur ) ) );
								cur += 4;

								if ( upright is { } uRot )
								{
									pos = uRot * pos;
									normal = (uRot * normal).Normal;
									var t = (uRot * new Vector3( tangent.x, tangent.y, tangent.z )).Normal;
									tangent = new Vector4( t.x, t.y, t.z, tangent.w );
								}

								var color = Color32.White;
								if ( hasColor )
								{
									if ( cur + 4 <= vBase + vertStride )
										color = new Color32( groupBuf[cur], groupBuf[cur + 1], groupBuf[cur + 2], groupBuf[cur + 3] );
									cur += 4;
								}

								var uv = Vector2.Zero;
								if ( hasUv0 && cur + 8 <= vBase + vertStride )
								{
									uv = new Vector2(
										BinaryPrimitives.ReadSingleLittleEndian( groupBuf.AsSpan( cur ) ),
										BinaryPrimitives.ReadSingleLittleEndian( groupBuf.AsSpan( cur + 4 ) ) );
									if ( !float.IsFinite( uv.x ) || !float.IsFinite( uv.y ) )
										uv = Vector2.Zero;
									cur += 8;
								}

								// Respawn VG rev4 packs TEXCOORD2 (secondary UV, e.g. Thunderdome Jumbotron skull artwork) right after UV0.
								var uv2 = uv;
								if ( hasUv0 && cur + 8 <= vBase + vertStride )
								{
									var candidate = new Vector2(
										BinaryPrimitives.ReadSingleLittleEndian( groupBuf.AsSpan( cur ) ),
										BinaryPrimitives.ReadSingleLittleEndian( groupBuf.AsSpan( cur + 4 ) ) );
									if ( float.IsFinite( candidate.x ) && float.IsFinite( candidate.y ) )
										uv2 = candidate;
								}

								meshBounds = meshBounds?.AddPoint( pos ) ?? new BBox( pos, pos );
								if ( useSkinning )
								{
									skinnedVerts[v] = new SkinnedVertex( pos, normal, tangent, uv, uv2, color, blendIdx, blendWgt );
									AddBoneBound( boneBounds, modelBones, blendIdx.r, blendWgt.r, pos );
									AddBoneBound( boneBounds, modelBones, blendIdx.g, blendWgt.g, pos );
									AddBoneBound( boneBounds, modelBones, blendIdx.b, blendWgt.b, pos );
									AddBoneBound( boneBounds, modelBones, blendIdx.a, blendWgt.a, pos );
								}
								else
								{
									rigidVerts[v] = new RigidVertex( pos, normal, tangent, uv, uv2, color );
								}
							}

							if ( meshBounds is not { } bounds )
								continue;

							computedBounds = computedBounds?.AddBBox( bounds ) ?? bounds;

							var material = GetMaterial( matSlot, trackUsed: true );
							if ( fastMapProp && assets.IsEffectCard( material ) )
								continue;

							var renderMesh = new Mesh( material );
							if ( useSkinning )
								renderMesh.CreateVertexBuffer( skinnedVerts.Length, skinnedVerts );
							else
								renderMesh.CreateVertexBuffer( rigidVerts.Length, rigidVerts );
							renderMesh.CreateIndexBuffer( indices.Length, indices );
							renderMesh.Bounds = bounds;

							if ( useBodyGroups )
								builder.AddMesh( renderMesh, lodLevel, bodyGroupNames[bp], mi );
							else if ( mi == 0 )
								builder.AddMesh( renderMesh, lodLevel );

							addedAnyMesh = true;
							if ( lodLevel > maxAddedLod )
								maxAddedLod = lodLevel;

							if ( lodHlodSubmeshes is not null && mi == 0 && rigidVerts is not null )
							{
								if ( !lodHlodSubmeshes.TryGetValue( lodLevel, out var hlodList ) )
									lodHlodSubmeshes[lodLevel] = hlodList = [];
								hlodList.Add( new HlodSubmesh( matSlot, rigidVerts, indices ) );
							}

							// Collect LOD 0 default-choice geometry for tracing, and per-LOD geometry for accurate concave collision.
							if ( mi == 0 )
							{
								if ( lodLevel == 0 )
								{
									var baseVertex = tracePositions.Count;
									Vector3[] subPositions = dynamicSubmeshes is not null ? new Vector3[useSkinning ? skinnedVerts.Length : rigidVerts.Length] : null;
									if ( useSkinning )
									{
										for ( var v = 0; v < skinnedVerts.Length; v++ )
										{
											var p = skinnedVerts[v].position;
											tracePositions.Add( p );
											if ( subPositions is not null ) subPositions[v] = p;
										}
									}
									else
									{
										for ( var v = 0; v < rigidVerts.Length; v++ )
										{
											var p = rigidVerts[v].position;
											tracePositions.Add( p );
											if ( subPositions is not null ) subPositions[v] = p;
										}
									}
									for ( var idx = 0; idx < indices.Length; idx++ )
										traceIndices.Add( baseVertex + indices[idx] );
									if ( subPositions is not null && subPositions.Length >= 3 && indices.Length >= 3 )
										dynamicSubmeshes.Add( (subPositions, indices) );
								}

								if ( fastMapProp )
								{
									if ( !lodCollision.TryGetValue( lodLevel, out var col ) )
										lodCollision[lodLevel] = col = ([], []);
									var baseCol = col.Positions.Count;
									if ( useSkinning )
									{
										for ( var v = 0; v < skinnedVerts.Length; v++ )
											col.Positions.Add( skinnedVerts[v].position );
									}
									else
									{
										for ( var v = 0; v < rigidVerts.Length; v++ )
											col.Positions.Add( rigidVerts[v].position );
									}
									for ( var idx = 0; idx < indices.Length; idx++ )
										col.Indices.Add( baseCol + indices[idx] );
								}
							}
						}
					}
				}
			}
		}

		if ( !addedAnyMesh )
			return null;

		// Calibrate Borealis LOD switch distances (metric ≈ worldDist / 19.2 at 1080p 90° FOV) AND zero out all
		// unused tail slots (maxAddedLod+1..7). ModelBuilder defaults slots 0..7 to [0,50,100,150,200,250,300,350],
		// and Borealis's RenderMesh.LodForScreenSize scans backwards from slot 7 down to 1: any non-zero tail slot
		// smaller than LOD 1 causes models to skip intermediate LODs and snap straight to the lowest LOD up close!
		const float BorealisUnitsPerMetric = 19.2f;
		var boundsRadius = computedBounds is { } cbLod ? MathF.Max( cbLod.Size.Length * 0.5f, 16f ) : 64f;
		var distMult = (!isStaticProp && !fastMapProp) ? 2.0f : 1.0f;
		var clampedMaxLod = Math.Min( maxAddedLod, 7 );
		var prevWorldDist = 0f;
		for ( var l = 0; l < 8; l++ )
		{
			if ( l == 0 || l > clampedMaxLod )
			{
				builder.WithLodDistance( l, 0f );
				continue;
			}
			var raw = l < rawLodThresholds.Length ? rawLodThresholds[l] : 0f;
			var rawWorld = raw > 0f && float.IsFinite( raw ) ? raw * 36f : 0f;
			var radiusFloor = boundsRadius * (2.5f + 2.5f * l) + l * 1800f;
			var worldDist = MathF.Max( boundsRadius * 2f + rawWorld, radiusFloor ) * distMult;
			var minStepWorld = MathF.Max( 1600f, boundsRadius * 2.0f ) * distMult;
			worldDist = MathF.Max( worldDist, prevWorldDist + minStepWorld );
			builder.WithLodDistance( l, worldDist / BorealisUnitsPerMetric );
			prevWorldDist = worldDist;
		}

		// Add material groups (skins) when multiple skin families exist and are permitted for this model.
		var allowedSkinFamilies = Math.Min( numSkinFamilies, MaxAllowedSkinFamilies( record.Name ) );
		Material[][] hlodSkinTable = null;
		if ( allowedSkinFamilies > 1 && numSkinRef > 0 && skinIndex > 0 && usedSlots.Count > 0 )
		{
			if ( lodHlodSubmeshes is not null )
				hlodSkinTable = new Material[allowedSkinFamilies][];
			for ( var skin = 0; skin < allowedSkinFamilies; skin++ )
			{
				var rowOfs = skinIndex + skin * numSkinRef * 2;
				if ( rowOfs + numSkinRef * 2 > hdr.Length ) break;
				var group = builder.AddMaterialGroup( $"Skin {skin}" );
				Material[] hlodRow = null;
				if ( hlodSkinTable is not null && skin > 0 )
					hlodSkinTable[skin] = hlodRow = new Material[numTextures];
				foreach ( var slot in usedSlots )
				{
					var matIdx = skin == 0 || slot >= numSkinRef
						? slot
						: BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( rowOfs + slot * 2 ) );
					var skinMat = GetMaterial( matIdx < numTextures ? matIdx : slot );
					group.AddMaterial( skinMat );
					if ( hlodRow is not null && (uint)slot < (uint)hlodRow.Length )
						hlodRow[slot] = assets.GetHlodMaterial( skinMat );
				}
			}
		}

		// Capture ONLY the coarsest LOD for per-cell HLOD merging (all finer LOD arrays are immediately eligible for GC).
		if ( lodHlodSubmeshes is { Count: > 0 } )
		{
			var coarseLod = -1;
			foreach ( var k in lodHlodSubmeshes.Keys )
				if ( k > coarseLod ) coarseLod = k;
			if ( coarseLod >= 0 && lodHlodSubmeshes.TryGetValue( coarseLod, out var coarseList ) && coarseList.Count > 0 )
			{
				var totalTris = 0;
				for ( var i = 0; i < coarseList.Count; i++ )
					totalTris += coarseList[i].Indices.Length / 3;
				if ( totalTris > 0 && totalTris <= MaxHlodSourceTriangles )
				{
					var hlodDefaultMats = new Material[numTextures];
					for ( var s = 0; s < numTextures; s++ )
					{
						if ( loadedMaterials[s] is { } dm )
							hlodDefaultMats[s] = assets.GetHlodMaterial( dm );
					}
					hlodSource = new HlodSource
					{
						Submeshes = coarseList.ToArray(),
						DefaultMaterials = hlodDefaultMats,
						SkinMaterials = hlodSkinTable,
						TotalTriangles = totalTris,
					};
				}
			}
		}

		// Add skeleton, attachments, hitboxes, RUI meshes, and animations if skinned.
		MdlFile.ImportedAnimations animations = null;
		int[] topoOrder = null;
		if ( useSkinning )
		{
			topoOrder = ComputeTopologicalOrder( bones );
			var sboxBones = new ModelBuilder.Bone[bones.Length];
			for ( var i = 0; i < bones.Length; i++ )
			{
				var bBox = boneBounds[i];
				if ( bBox is { } b )
					bBox = b.Grow( 1f );
				else if ( i == 0 && computedBounds is { } cbRoot )
				{
					// Ensure root bone covers the model's bounds if vertices were unweighted/unassigned.
					BBox? localRoot = null;
					foreach ( var corner in cbRoot.Corners )
					{
						var lc = modelBones[0].ToLocal( new Transform( corner ) ).Position;
						localRoot = localRoot?.AddPoint( lc ) ?? new BBox( lc, lc );
					}
					bBox = localRoot?.Grow( 1f );
				}

				sboxBones[i] = new ModelBuilder.Bone(
					bones[i].Name,
					bones[i].Parent >= 0 ? bones[bones[i].Parent].Name : null,
					modelBones[i].Position,
					modelBones[i].Rotation )
				{
					Bounds = bBox
				};
			}
			builder.AddBones( sboxBones );
			if ( !fastMapProp )
			{
				AddAttachments( builder, hdr, bones );
				AddHitboxes( builder, hdr, bones );
			}

			if ( host is not null && resourceName is not null )
			{
				animations = ApexAnimations.Import( assets, record, bones, topoOrder, upright );
				if ( animations is not null )
				{
					var sequences = animations.StoredSequences();
					host.ConfigureSequenceEvents( sequences );
					builder.WithData( sequences );
					if ( animations.PoseParameters.Length > 0 )
						builder.WithData( animations.PoseParameters );
					builder.WithData( new SourceModelAnimationData
					{
						Skeleton = SourceAnimations.SkeletonPath( resourceName ),
						ClipFolder = SourceAnimations.ClipFolder( resourceName ),
						GroundBones = animations.GroundBones,
						Clips = animations.Clips.Select( c => c.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray(),
					} );
				}
			}
			else if ( animationSource is { IsValid: true, IsError: false } )
			{
				// Dynamically loaded Legend skin RPaks share their base Legend's arig/skeleton and mounted 3P animation clips.
				if ( animationSource.GetData<SourceModelSequenceData[]>() is { Length: > 0 } srcSeqs )
					builder.WithData( srcSeqs );
				if ( animationSource.GetData<SourceModelPoseLayerData[]>() is { Length: > 0 } srcPoses )
					builder.WithData( srcPoses );
				if ( animationSource.GetData<SourceModelAnimationData>() is { } srcAnimData )
					builder.WithData( srcAnimData );
			}
		}

		// Preserve embedded RUI meshes (mstudioruimesh_t) for both skinned weapon/optic models
		// and static world screen props (flexscreens, arena banners, monitor screens).
		var embeddedRuiMeshes = ParseRuiMeshes( hdr, bones );
		if ( embeddedRuiMeshes.Length > 0 )
			builder.WithData( new ApexRuiMeshSet { Meshes = embeddedRuiMeshes } );

		// Build real articulated per-bone ragdoll physics for skinned Apex NPCs & creatures (humanoids, Legends, dummies,
		// spectres, stalkers, MRVNs, prowlers, spiders) so they collapse into real physics ragdolls on death instead of T-posing!
		var isViewModel = !string.IsNullOrEmpty( resourceName ) && (
			resourceName.Contains( "ptpov_", StringComparison.OrdinalIgnoreCase )
			|| resourceName.Contains( "pov_", StringComparison.OrdinalIgnoreCase )
			|| resourceName.EndsWith( "_v.rmdl.vmdl", StringComparison.OrdinalIgnoreCase )
			|| resourceName.EndsWith( "_v.rmdl", StringComparison.OrdinalIgnoreCase ) );
		var hasRagdollPhysics = useSkinning && !isStaticProp && !fastMapProp && !isViewModel
			&& TryAddRagdollPhysics( builder, bones, modelBones, host );

		// Add trace + accurate concave collision geometry for all map/static props (using LOD0/LOD1 concave mesh so
		// large floors like td2_center_platforms_01, rocks, walls, and doorways are 100% solid & walkable without sealing arches!).
		if ( !hasRagdollPhysics && tracePositions.Count > 0 && traceIndices.Count >= 3 )
		{
			var maxTrace = fastMapProp ? 6000 : 12000;
			if ( traceIndices.Count <= maxTrace )
				builder.AddTraceMesh( tracePositions, traceIndices );

			if ( fastMapProp )
			{
				// Pick the highest-detail LOD <= 60,000 indices (20k tris); if LOD0 is massive (e.g. giant central arena platform),
				// fall back to the first LOD <= 90,000 indices, or coarsest non-empty LOD — NEVER leave a huge solid floor without collision!
				(List<Vector3> Positions, List<int> Indices)? chosenCol = null;
				foreach ( var kv in lodCollision )
				{
					if ( kv.Value.Indices.Count >= 3 && kv.Value.Indices.Count <= 60000 )
					{
						chosenCol = kv.Value;
						break;
					}
				}
				if ( chosenCol is null && lodCollision.Count > 0 )
				{
					foreach ( var kv in lodCollision )
					{
						if ( kv.Value.Indices.Count >= 3 && kv.Value.Indices.Count <= 90000 )
						{
							chosenCol = kv.Value;
							break;
						}
					}
				}
				if ( chosenCol is null && lodCollision.Count > 0 )
				{
					var fallback = lodCollision.Values.Last();
					if ( fallback.Indices.Count >= 3 )
						chosenCol = fallback;
				}

				if ( chosenCol is { } col )
					builder.AddCollisionMesh( col.Positions, col.Indices );
				else if ( computedBounds is { } cb && cb.Size.Length < 48f )
					builder.AddCollisionBox( cb.Size * 0.5f, cb.Center );
			}
			else if ( !isViewModel )
			{
				// Spawnlist / dynamic physics props MUST use convex hulls/boxes attached to a physics body (AddCollisionMesh
				// is static-only in Rubikon and causes dynamic Rigidbodies to fall straight through the floor!).
				// Build accurate compound convex hulls per submesh or spatial cluster so props sit solidly on the floor
				// and collide tightly along their real silhouette instead of a crude bounding box.
				AddDynamicCompoundPhysics( builder, dynamicSubmeshes, tracePositions, traceIndices, computedBounds, host );
			}
		}

		BBox viewBounds;
		if ( computedBounds is { } cb2 )
		{
			viewBounds = cb2;
		}
		else if ( IsValidBounds( record.BBoxMin, record.BBoxMax ) )
		{
			var rawBounds = new BBox( record.BBoxMin, record.BBoxMax );
			if ( upright is { } uRot )
			{
				BBox? rotBounds = null;
				foreach ( var c in rawBounds.Corners )
				{
					var rc = uRot * c;
					rotBounds = rotBounds?.AddPoint( rc ) ?? new BBox( rc, rc );
				}
				viewBounds = rotBounds!.Value;
			}
			else
			{
				viewBounds = rawBounds;
			}
		}
		else
		{
			viewBounds = new BBox( new Vector3( -16 ), new Vector3( 16 ) );
		}
		builder.WithViewBounds( viewBounds );
		builder.WithHullBounds( viewBounds );

		var result = builder.Create();
		if ( animations is not null && topoOrder is not null && host is not null && resourceName is not null )
		{
			// Emit skeleton bones in topological parent-before-child order so SkeletonBuilder never fails.
			var skeletonBones = new (string Name, string Parent, Transform Local)[topoOrder.Length];
			for ( var k = 0; k < topoOrder.Length; k++ )
			{
				var i = topoOrder[k];
				var built = result.Bones.GetBone( bones[i].Name );
				if ( built is null )
					skeletonBones[k] = (bones[i].Name, null, Transform.Zero);
				else
					skeletonBones[k] = (bones[i].Name, built.Parent?.Name,
						built.Parent is null ? built.LocalTransform : built.Parent.LocalTransform.ToLocal( built.LocalTransform ));
			}
			host.AddAnimations( resourceName, new SourceAnimations(
				skeletonBones,
				animations.BoneMasks,
				animations.Clips,
				animations.IkEndBones,
				animations.GroundBones,
				animations.BakeStack ) );
		}
		return result;
	}

	private static void AddBoneBound( BBox?[] boneBounds, Transform[] modelBones, byte boneIdx, byte weight, Vector3 modelPos )
	{
		if ( weight == 0 || boneIdx >= boneBounds.Length )
			return;
		var local = modelBones[boneIdx].ToLocal( new Transform( modelPos ) ).Position;
		if ( !float.IsFinite( local.x ) || !float.IsFinite( local.y ) || !float.IsFinite( local.z ) )
			return;
		boneBounds[boneIdx] = boneBounds[boneIdx]?.AddPoint( local ) ?? new BBox( local, local );
	}

	private static ApexRuiMeshData[] ParseRuiMeshes( byte[] hdr, ApexAnimations.RigBone[] bones )
	{
		if ( hdr.Length < 0xA2 )
			return [];
		var panelCount = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0x9E ) );
		var panelRel = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( 0xA0 ) );
		if ( panelCount == 0 || panelRel == 0 || panelCount > 64 )
			return [];

		var panelBase = FixOffset( panelRel );
		if ( panelBase <= 0 || panelBase + panelCount * 8 > hdr.Length )
			return [];

		var result = new List<ApexRuiMeshData>( panelCount );
		for ( var i = 0; i < panelCount; i++ )
		{
			var entryOfs = panelBase + i * 8;
			var meshRel = BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( entryOfs + 4 ) );
			var rec = entryOfs + meshRel;
			if ( rec < 0 || rec + 0x1C > hdr.Length ) continue;

			// Apex RMDL v16-v21 mstudioruimesh_t (0x1C header + inline null-terminated name):
			// +0x00 int16 numParents, +0x02 int16 numVerts, +0x04 int16 numFaces, +0x06 uint16 firstMirrored
			// +0x08 int32 parentOfs, +0x0C int32 vertOfs, +0x10 int32 vertMapOfs, +0x14 int32 faceIdxOfs, +0x18 int32 boundsOfs
			var parentCount = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( rec ) );
			var vertCount = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( rec + 2 ) );
			var faceCount = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( rec + 4 ) );
			var firstMirrored = BinaryPrimitives.ReadUInt16LittleEndian( hdr.AsSpan( rec + 6 ) );
			var parentOfs = rec + BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( rec + 8 ) );
			var vertOfs = rec + BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( rec + 12 ) );
			var idxOfs = rec + BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( rec + 20 ) );
			var boundsOfs = rec + BinaryPrimitives.ReadInt32LittleEndian( hdr.AsSpan( rec + 24 ) );

			if ( parentCount <= 0 || vertCount <= 0 || vertCount > 4096 || faceCount <= 0 || faceCount > 2048 )
				continue;
			if ( parentOfs < 0 || parentOfs + 2 > hdr.Length ) continue;
			if ( vertOfs < 0 || vertOfs + vertCount * 16 > hdr.Length ) continue;
			if ( idxOfs < 0 || idxOfs + faceCount * 6 > hdr.Length ) continue;
			if ( boundsOfs < 0 || boundsOfs + faceCount * 32 > hdr.Length ) continue;

			var boneIdx = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( parentOfs ) );
			string boneName;
			if ( bones is { Length: > 0 } )
			{
				if ( boneIdx < 0 || boneIdx >= bones.Length ) continue;
				boneName = bones[boneIdx].Name;
			}
			else
			{
				boneName = "root";
			}

			var name = ReadNullString( hdr, rec + 0x1C );
			if ( string.IsNullOrWhiteSpace( name ) ) name = $"rui_{i}";

			var verts = new Vector3[vertCount];
			for ( var v = 0; v < vertCount; v++ )
			{
				var vo = vertOfs + v * 16;
				verts[v] = new Vector3(
					BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( vo + 4 ) ),
					BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( vo + 8 ) ),
					BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( vo + 12 ) ) );
			}

			var faces = new ApexRuiFaceData[faceCount];
			for ( var f = 0; f < faceCount; f++ )
			{
				var io = idxOfs + f * 6;
				var a = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( io ) );
				var b = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( io + 2 ) );
				var c = BinaryPrimitives.ReadInt16LittleEndian( hdr.AsSpan( io + 4 ) );
				var uo = boundsOfs + f * 32;
				var uvs = new Vector2[4];
				for ( var k = 0; k < 4; k++ )
				{
					uvs[k] = new Vector2(
						BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( uo + k * 4 ) ),
						BinaryPrimitives.ReadSingleLittleEndian( hdr.AsSpan( uo + 16 + k * 4 ) ) );
				}
				faces[f] = new ApexRuiFaceData( a, b, c, uvs );
			}

			result.Add( new ApexRuiMeshData( name, boneName, verts, faces, firstMirrored ) );
		}

		return result.ToArray();
	}

	/// <summary>
	/// Builds accurate dynamic compound convex hull physics for Spawnlist / non-static Apex props so dynamic
	/// <see cref="Rigidbody"/> props never fall through the floor and follow the prop's actual 3D contour instead of
	/// a crude bounding box.
	/// </summary>
	private static void AddDynamicCompoundPhysics(
		ModelBuilder builder,
		List<(Vector3[] Positions, int[] Indices)> submeshes,
		List<Vector3> allPositions,
		List<int> allIndices,
		BBox? computedBounds,
		RespawnGameMount host )
	{
		if ( computedBounds is not { } cb || cb.Size.Length <= 0.1f )
			return;

		var size = cb.Size;
		var volume = MathF.Max( 1f, MathF.Max( size.x, 2f ) * MathF.Max( size.y, 2f ) * MathF.Max( size.z, 2f ) );
		var mass = Math.Clamp( MathF.Pow( volume, 0.72f ) * 0.045f, 8f, 320f );
		var surface = host?.GetSurface( "metal", null ) ?? Surface.FindByName( "metal" ) ?? Surface.FindByName( "default" );
		var body = builder.AddBody( mass, surface );
		var simplify = new PhysicsBodyBuilder.HullSimplify { Method = PhysicsBodyBuilder.SimplifyMethod.IVR };
		var addedHulls = 0;

		static bool TryAddClusterHull( PhysicsBodyBuilder target, List<Vector3> pts, PhysicsBodyBuilder.HullSimplify simp )
		{
			if ( pts is null || pts.Count < 3 )
				return false;

			var b = new BBox( pts[0], pts[0] );
			for ( var i = 1; i < pts.Count; i++ )
				b = b.AddPoint( pts[i] );
			var sz = b.Size;
			if ( MathF.Max( sz.x, MathF.Max( sz.y, sz.z ) ) < 0.75f )
				return false;

			// Subsample huge point clouds evenly before IVR simplification to keep build time sub-millisecond.
			const int maxSamplePts = 192;
			Vector3[] sampled;
			if ( pts.Count <= maxSamplePts )
			{
				sampled = pts.ToArray();
			}
			else
			{
				sampled = new Vector3[maxSamplePts];
				var step = (float)pts.Count / maxSamplePts;
				for ( var i = 0; i < maxSamplePts; i++ )
					sampled[i] = pts[(int)(i * step)];
			}

			// Thin/planar meshes (holosprays, posters, signs, glass panes, thin walls) have zero 3D volume along
			// their thin axis and would be dropped by convex hull generation; pad them symmetrically so they stay solid.
			var thinX = sz.x < 1.5f;
			var thinY = sz.y < 1.5f;
			var thinZ = sz.z < 1.5f;
			if ( thinX || thinY || thinZ )
			{
				var pad = new Vector3( thinX ? 1.25f : 0f, thinY ? 1.25f : 0f, thinZ ? 1.25f : 0f );
				var padded = new Vector3[sampled.Length * 2];
				for ( var i = 0; i < sampled.Length; i++ )
				{
					padded[i * 2] = sampled[i] - pad;
					padded[i * 2 + 1] = sampled[i] + pad;
				}
				sampled = padded;
			}

			if ( sampled.Length < 4 )
				return false;

			target.AddHull( sampled, simplify: sampled.Length > 44 ? simp : null );
			return true;
		}

		// Strategy 1: Multi-part prop with 2..14 distinct submeshes -> one tight convex hull per submesh part!
		// (Skip if one submesh contains almost all triangles and is huge/concave — Strategy 2 decomposes it better.)
		var usePerSubmesh = false;
		if ( submeshes is { Count: >= 2 and <= 14 } )
		{
			var maxSubTris = 0;
			var totalTris = 0;
			for ( var i = 0; i < submeshes.Count; i++ )
			{
				var t = submeshes[i].Indices.Length / 3;
				totalTris += t;
				if ( t > maxSubTris ) maxSubTris = t;
			}
			usePerSubmesh = totalTris > 0 && (maxSubTris < totalTris * 0.85f || MathF.Max( size.x, MathF.Max( size.y, size.z ) ) < 40f);
		}

		if ( usePerSubmesh )
		{
			var pts = new List<Vector3>();
			for ( var i = 0; i < submeshes.Count; i++ )
			{
				pts.Clear();
				pts.AddRange( submeshes[i].Positions );
				if ( TryAddClusterHull( body, pts, simplify ) )
					addedHulls++;
			}
		}
		else if ( allPositions.Count >= 3 && allIndices.Count >= 3 )
		{
			var maxDim = MathF.Max( size.x, MathF.Max( size.y, size.z ) );
			var triCount = allIndices.Count / 3;

			if ( maxDim < 28f || triCount < 24 )
			{
				// Compact prop (grenade, bottle, helmet, small crate, cone, barrel): single tight convex hull!
				if ( TryAddClusterHull( body, allPositions, simplify ) )
					addedHulls++;
			}
			else
			{
				// Medium/large or concave prop (L-barricade, ramp, arch, furniture, console, vehicle, staircase):
				// partition triangles into spatial cells along the 2 longest axes (up to 3x2x2 = 12 convex clusters)
				// so cutouts, doorways, under-tables, and L-shapes stay accurately hollow!
				var nx = size.x >= maxDim * 0.65f ? 3 : (size.x >= maxDim * 0.30f ? 2 : 1);
				var ny = size.y >= maxDim * 0.65f ? 3 : (size.y >= maxDim * 0.30f ? 2 : 1);
				var nz = size.z >= maxDim * 0.65f ? 2 : (size.z >= maxDim * 0.35f ? 2 : 1);
				if ( nx * ny * nz > 12 )
				{
					if ( nx == 3 && ny == 3 ) ny = 2;
					if ( nx * ny * nz > 12 ) nz = 1;
				}

				var cellCount = nx * ny * nz;
				var buckets = new List<Vector3>[cellCount];
				var invSize = new Vector3(
					size.x > 1e-3f ? nx / size.x : 0f,
					size.y > 1e-3f ? ny / size.y : 0f,
					size.z > 1e-3f ? nz / size.z : 0f );

				for ( var t = 0; t + 2 < allIndices.Count; t += 3 )
				{
					var i0 = allIndices[t];
					var i1 = allIndices[t + 1];
					var i2 = allIndices[t + 2];
					if ( (uint)i0 >= (uint)allPositions.Count || (uint)i1 >= (uint)allPositions.Count || (uint)i2 >= (uint)allPositions.Count )
						continue;
					var p0 = allPositions[i0];
					var p1 = allPositions[i1];
					var p2 = allPositions[i2];
					var c = (p0 + p1 + p2) * (1f / 3f) - cb.Mins;
					var gx = Math.Clamp( (int)(c.x * invSize.x), 0, nx - 1 );
					var gy = Math.Clamp( (int)(c.y * invSize.y), 0, ny - 1 );
					var gz = Math.Clamp( (int)(c.z * invSize.z), 0, nz - 1 );
					var bi = (gz * ny + gy) * nx + gx;
					var list = buckets[bi] ??= new List<Vector3>( 64 );
					list.Add( p0 );
					list.Add( p1 );
					list.Add( p2 );
				}

				for ( var bi = 0; bi < cellCount; bi++ )
				{
					if ( buckets[bi] is { Count: >= 3 } list && TryAddClusterHull( body, list, simplify ) )
						addedHulls++;
				}
			}
		}

		// Guaranteed solid fallback so NO prop on the Spawnlist can ever fall through the floor.
		if ( addedHulls == 0 )
		{
			var half = Vector3.Max( cb.Size * 0.5f, new Vector3( 1.5f ) );
			body.AddBox( half, new Transform( cb.Center ) );
		}

		builder.WithMass( mass );
	}

	private static bool TryAddRagdollPhysics( ModelBuilder builder, ApexAnimations.RigBone[] bones, Transform[] modelBones, RespawnGameMount host )
	{
		if ( bones is null || bones.Length < 10 || modelBones is null || modelBones.Length != bones.Length )
			return false;

		var byName = new Dictionary<string, int>( bones.Length, StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < bones.Length; i++ )
			byName.TryAdd( bones[i].Name, i );

		var isHumanoid = byName.ContainsKey( "def_c_hip" ) && (byName.ContainsKey( "def_c_spineC" ) || byName.ContainsKey( "def_c_spineB" ));
		var isProwler = !isHumanoid && byName.ContainsKey( "def_c_spine_1" ) && byName.ContainsKey( "def_c_spine_7" );
		var isSpider = !isHumanoid && !isProwler && byName.ContainsKey( "def_c_hips" ) && byName.ContainsKey( "def_c_abdomen" );
		if ( !isHumanoid && !isProwler && !isSpider )
			return false;

		var surface = host?.GetSurface( "flesh", "ragdoll" ) ?? Surface.FindByName( "flesh" ) ?? Surface.FindByName( "default" );
		var bodyIdxByBone = new Dictionary<int, int>();
		var totalMass = 0f;

		int AddPart( string boneName, string parentBoneName, string tipBoneName, float mass, float radius, float swing = 55f, float twist = 35f, bool sphere = false )
		{
			if ( !byName.TryGetValue( boneName, out var bIdx ) )
				return -1;
			var pose = modelBones[bIdx];
			var body = builder.AddBody( mass, surface, bones[bIdx].Name )
				.SetBindPose( pose )
				.SetDamping( 0.45f, 2.2f );

			if ( sphere || string.IsNullOrEmpty( tipBoneName ) || !byName.TryGetValue( tipBoneName, out var tIdx ) )
			{
				body.AddSphere( new Sphere( Vector3.Zero, radius ) );
			}
			else
			{
				var tipLocal = pose.PointToLocal( modelBones[tIdx].Position );
				var len = tipLocal.Length;
				if ( len < 1.5f )
					body.AddSphere( new Sphere( Vector3.Zero, radius ) );
				else
				{
					// Inset capsule endpoints slightly so adjacent bone bodies never interpenetrate and jitter.
					var inset = MathF.Min( len * 0.14f, radius * 0.45f );
					var dir = tipLocal / len;
					var a = dir * inset;
					var b = dir * MathF.Max( inset + 0.5f, len - inset );
					body.AddCapsule( new Capsule( a, b, radius ) );
				}
			}

			var myBodyIdx = bodyIdxByBone.Count;
			bodyIdxByBone[bIdx] = myBodyIdx;
			totalMass += mass;

			if ( !string.IsNullOrEmpty( parentBoneName ) && byName.TryGetValue( parentBoneName, out var pBoneIdx )
				&& bodyIdxByBone.TryGetValue( pBoneIdx, out var pBodyIdx ) )
			{
				var parentFrame = modelBones[pBoneIdx].ToLocal( pose );
				builder.AddBallJoint( myBodyIdx, pBodyIdx, Transform.Zero, parentFrame, false )
					.WithSwingLimit( Math.Clamp( swing, 10f, 88f ) )
					.WithTwistLimit( -twist, twist )
					.WithTargetVelocity( Vector3.Zero )
					.WithMaxTorque( 14f );
			}

			return myBodyIdx;
		}

		if ( isHumanoid )
		{
			var midSpine = byName.ContainsKey( "def_c_spineB" ) ? "def_c_spineB" : "def_c_spineA";
			var chest = byName.ContainsKey( "def_c_spineC" ) ? "def_c_spineC" : midSpine;

			AddPart( "def_c_hip", null, midSpine, 16f, 6.2f );
			AddPart( midSpine, "def_c_hip", chest, 14f, 6.0f, swing: 32f, twist: 22f );
			if ( chest != midSpine )
				AddPart( chest, midSpine, "def_c_neckA", 16f, 6.4f, swing: 32f, twist: 22f );
			AddPart( "def_c_head", chest, null, 5.5f, 5.0f, swing: 42f, twist: 45f, sphere: true );

			AddPart( "def_l_shoulder", chest, "def_l_elbow", 4.5f, 3.2f, swing: 78f, twist: 45f );
			AddPart( "def_l_elbow", "def_l_shoulder", "def_l_wrist", 3.2f, 2.7f, swing: 68f, twist: 35f );
			AddPart( "def_r_shoulder", chest, "def_r_elbow", 4.5f, 3.2f, swing: 78f, twist: 45f );
			AddPart( "def_r_elbow", "def_r_shoulder", "def_r_wrist", 3.2f, 2.7f, swing: 68f, twist: 35f );

			AddPart( "def_l_thigh", "def_c_hip", "def_l_knee", 9.5f, 4.4f, swing: 68f, twist: 30f );
			AddPart( "def_l_knee", "def_l_thigh", "def_l_ankle", 5.5f, 3.5f, swing: 65f, twist: 20f );
			AddPart( "def_r_thigh", "def_c_hip", "def_r_knee", 9.5f, 4.4f, swing: 68f, twist: 30f );
			AddPart( "def_r_knee", "def_r_thigh", "def_r_ankle", 5.5f, 3.5f, swing: 65f, twist: 20f );
		}
		else if ( isProwler )
		{
			AddPart( "def_c_spine_1", null, "def_c_spine_4", 20f, 7.5f );
			AddPart( "def_c_spine_4", "def_c_spine_1", "def_c_spine_7", 18f, 7.5f, swing: 35f, twist: 25f );
			AddPart( "def_c_spine_7", "def_c_spine_4", "def_c_neck_2", 22f, 8.5f, swing: 35f, twist: 25f );
			AddPart( "def_c_neck_2", "def_c_spine_7", "def_c_neck_5", 10f, 5.5f, swing: 45f, twist: 35f );
			AddPart( "def_c_neck_5", "def_c_neck_2", null, 8f, 6.2f, swing: 40f, twist: 35f, sphere: true );

			AddPart( "def_l_arm_1", "def_c_spine_7", "def_l_arm_2", 7f, 4.2f, swing: 70f, twist: 35f );
			AddPart( "def_l_arm_2", "def_l_arm_1", "def_l_arm_4", 5f, 3.4f, swing: 65f, twist: 25f );
			AddPart( "def_r_arm_1", "def_c_spine_7", "def_r_arm_2", 7f, 4.2f, swing: 70f, twist: 35f );
			AddPart( "def_r_arm_2", "def_r_arm_1", "def_r_arm_4", 5f, 3.4f, swing: 65f, twist: 25f );

			AddPart( "def_l_leg_1", "def_c_spine_1", "def_l_leg_2", 8f, 4.5f, swing: 65f, twist: 30f );
			AddPart( "def_l_leg_2", "def_l_leg_1", "def_l_leg_4", 5f, 3.4f, swing: 65f, twist: 25f );
			AddPart( "def_r_leg_1", "def_c_spine_1", "def_r_leg_2", 8f, 4.5f, swing: 65f, twist: 30f );
			AddPart( "def_r_leg_2", "def_r_leg_1", "def_r_leg_4", 5f, 3.4f, swing: 65f, twist: 25f );

			AddPart( "def_c_tail_1", "def_c_spine_1", "def_c_tail_4", 4f, 3.0f, swing: 55f, twist: 30f );
			AddPart( "def_c_tail_4", "def_c_tail_1", "def_c_tail_7", 3f, 2.2f, swing: 55f, twist: 30f );
		}
		else if ( isSpider )
		{
			AddPart( "def_c_hips", null, "def_c_abdomen", 10f, 5.5f, sphere: true );
			AddPart( "def_c_abdomen", "def_c_hips", null, 8f, 6.0f, swing: 35f, twist: 25f, sphere: true );
			AddPart( "def_c_head", "def_c_hips", null, 4f, 4.0f, swing: 45f, twist: 30f, sphere: true );
			AddPart( "def_l_front_leg_thigh", "def_c_hips", "def_l_front_leg_ankle", 2.5f, 2.0f, swing: 65f, twist: 30f );
			AddPart( "def_r_front_leg_thigh", "def_c_hips", "def_r_front_leg_ankle", 2.5f, 2.0f, swing: 65f, twist: 30f );
			AddPart( "def_r_mid_leg_thigh", "def_c_hips", "def_r_mid_leg_ankle", 2.5f, 2.0f, swing: 65f, twist: 30f );
		}

		if ( bodyIdxByBone.Count < 3 )
			return false;

		builder.WithMass( MathF.Max( 15f, totalMass ) );
		return true;
	}

	private static bool IsValidBounds( Vector3 min, Vector3 max ) =>
		float.IsFinite( min.x ) && float.IsFinite( min.y ) && float.IsFinite( min.z )
		&& float.IsFinite( max.x ) && float.IsFinite( max.y ) && float.IsFinite( max.z )
		&& min.x <= max.x && min.y <= max.y && min.z <= max.z
		&& (max - min).LengthSquared > 1e-4f;

	private static void UnpackWeights( byte[] buf, int offset, int extraWeightOfs, int extraWeightSize,
		ushort[] boneMap, int boneCount, bool usesExtraWeights, out Color32 indices, out Color32 weights )
	{
		Span<int> b = stackalloc int[16];
		Span<int> w = stackalloc int[16];
		var count = 0;

		var w0 = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( offset ) );
		var w1 = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( offset + 2 ) );
		var remaining = 32767;

		int MapBone( int raw )
		{
			var mapped = raw >= 0 && raw < boneMap.Length ? boneMap[raw] : raw;
			return mapped >= 0 && mapped < boneCount ? mapped : 0;
		}

		if ( usesExtraWeights )
		{
			var packedIdx = BinaryPrimitives.ReadUInt32LittleEndian( buf.AsSpan( offset + 4 ) );
			var firstBone = (int)(packedIdx & 0x3FFu);
			var lastBone = (int)((packedIdx >> 10) & 0x3FFu);
			var extraCount = (int)((packedIdx >> 24) & 0xFFu);

			b[count] = MapBone( firstBone );
			w[count] = w0;
			remaining -= w0;
			count++;

			if ( extraCount > 1 && extraWeightOfs >= 0 )
			{
				for ( var i = 1; i < extraCount && count < 15; i++ )
				{
					var eOfs = extraWeightOfs + (w1 + i - 1) * 4;
					if ( eOfs + 4 > extraWeightOfs + extraWeightSize || eOfs + 4 > buf.Length )
						break;
					var ew = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( eOfs ) );
					var eb = BinaryPrimitives.ReadUInt16LittleEndian( buf.AsSpan( eOfs + 2 ) );
					b[count] = MapBone( eb );
					w[count] = ew;
					remaining -= ew;
					count++;
				}
			}

			if ( extraCount > 0 && count < 16 )
			{
				b[count] = MapBone( lastBone );
				w[count] = Math.Max( 0, remaining );
				count++;
			}
		}
		else
		{
			var boneCountExtra = Math.Min( (int)buf[offset + 7], 2 );
			for ( var i = 0; i < boneCountExtra; i++ )
			{
				var wi = i == 0 ? w0 : w1;
				b[count] = MapBone( buf[offset + 4 + i] );
				w[count] = wi;
				remaining -= wi;
				count++;
			}
			b[count] = MapBone( buf[offset + 4 + boneCountExtra] );
			w[count] = Math.Max( 0, remaining );
			count++;
		}

		// Keep the top 4 weights (s&box SkinnedVertex supports 4 influences).
		if ( count > 4 )
		{
			for ( var i = 0; i < 4; i++ )
			{
				var best = i;
				for ( var j = i + 1; j < count; j++ )
					if ( w[j] > w[best] ) best = j;
				if ( best != i )
				{
					(b[i], b[best]) = (b[best], b[i]);
					(w[i], w[best]) = (w[best], w[i]);
				}
			}
			count = 4;
		}

		var total = 0;
		for ( var i = 0; i < count; i++ )
			total += w[i];

		if ( total <= 0 )
		{
			indices = new Color32( (byte)Math.Clamp( b[0], 0, 255 ), 0, 0, 0 );
			weights = new Color32( 255, 0, 0, 0 );
			return;
		}

		Span<byte> outIdx = stackalloc byte[4];
		Span<byte> outWgt = stackalloc byte[4];
		var sum = 0;
		for ( var i = 0; i < count; i++ )
		{
			outIdx[i] = (byte)Math.Clamp( b[i], 0, 255 );
			var scaled = (int)Math.Round( w[i] * 255.0 / total );
			outWgt[i] = (byte)Math.Clamp( scaled, 0, 255 );
			sum += outWgt[i];
		}
		if ( sum != 255 && count > 0 )
			outWgt[0] = (byte)Math.Clamp( outWgt[0] + (255 - sum), 0, 255 );

		indices = new Color32( outIdx[0], outIdx[1], outIdx[2], outIdx[3] );
		weights = new Color32( outWgt[0], outWgt[1], outWgt[2], outWgt[3] );
	}
}

/// <summary>Loads an Apex Legends RMDL model resource (with skeleton, attachments, hitboxes, and animations) into s&amp;box.</summary>
internal sealed class ApexModelLoader( string modelPath ) : ResourceLoader<R5.ApexMount>
{
	protected override object Load()
	{
		if ( ApexAssets.IsBlacklistedModelPath( modelPath ) )
			return null;
		if ( Host.Assets is not { } assets )
			return null;
		if ( !assets.TryGetModelGuid( modelPath, out var guid ) )
			return null;
		if ( assets.GetModelRecord( guid ) is not { } record )
			return null;
		return ApexModelBuilder.Build( assets, record, Path, Host );
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = default;
		if ( name.Equals( SourceAnimations.SkeletonName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationSkeleton;
			return new SkeletonLoader();
		}

		if ( name.Equals( PickupPoseLoader.FileName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationGraph;
			return new PickupPoseLoader();
		}

		if ( !name.EndsWith( ".anim", StringComparison.OrdinalIgnoreCase ) )
			return null;

		type = ResourceType.AnimationClip;
		return new ClipLoader( name[..^5] );
	}
}

/// <summary>A single triangle + UV bounds inside an Apex Legends RMDL RUI panel mesh.</summary>
public readonly record struct ApexRuiFaceData( short A, short B, short C, Vector2[] UVs );

/// <summary>An embedded RUI panel mesh parsed from an Apex Legends RMDL header (ammo counter or holographic optic).</summary>
public readonly record struct ApexRuiMeshData( string Name, string BoneName, Vector3[] Vertices, ApexRuiFaceData[] Faces, int FirstMirrored = int.MaxValue );

/// <summary>Model GameData wrapper storing embedded RUI panel meshes for an Apex Legends RMDL model.</summary>
[Sandbox.ModelEditor.GameData( "apex_rui_meshes" ), Hide]
public sealed class ApexRuiMeshSet
{
	public ApexRuiMeshData[] Meshes { get; set; } = [];
}
