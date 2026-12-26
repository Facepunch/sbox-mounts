using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Source1.Vtmb;

internal sealed partial class MdlFile
{
	private const int HeaderSize = 424;
	private const int BoneStride = 160;
	private const int BodyPartStride = 16;
	private const int ModelStride = 224;
	private const int MeshStride = 60;
	private const int TextureStride = 20;
	private const int EyeballStride = 140;
	private const int FlexStride = 32;
	private const int FlexDescStride = 4;
	private const int AttachmentStride = 60;
	private const int HitboxSetStride = 12;
	private const int HitboxStride = 32;
	private const int MouthStride = 20;

	/// <summary>Bounds-checked little-endian access to the declared MDL image.</summary>
	private readonly struct Image( byte[] data, int length )
	{
		public int Length => length;
		public ReadOnlySpan<byte> Bytes => data.AsSpan( 0, length );

		public void Validate( long offset, long count, int stride, string what )
		{
			if ( count < 0 || offset < 0 || offset > length || count * stride > length - offset )
				throw new InvalidDataException( $"MDL {what} range is outside the file." );
		}

		private ReadOnlySpan<byte> At( long offset, int size )
		{
			Validate( offset, 1, size, "field" );
			return data.AsSpan( (int)offset, size );
		}

		public byte Byte( long offset ) => At( offset, 1 )[0];
		public short Short( long offset ) => BinaryPrimitives.ReadInt16LittleEndian( At( offset, 2 ) );
		public ushort UShort( long offset ) => BinaryPrimitives.ReadUInt16LittleEndian( At( offset, 2 ) );
		public int Int( long offset ) => BinaryPrimitives.ReadInt32LittleEndian( At( offset, 4 ) );
		public float Float( long offset ) => BinaryPrimitives.ReadSingleLittleEndian( At( offset, 4 ) );
		public Vector3 Vector( long offset ) => new( Float( offset ), Float( offset + 4 ), Float( offset + 8 ) );
		public Vector4 Vector4( long offset ) => new( Float( offset ), Float( offset + 4 ), Float( offset + 8 ), Float( offset + 12 ) );

		public Matrix3x4 Matrix( long offset ) => new()
		{
			M11 = Float( offset ),
			M12 = Float( offset + 4 ),
			M13 = Float( offset + 8 ),
			M14 = Float( offset + 12 ),
			M21 = Float( offset + 16 ),
			M22 = Float( offset + 20 ),
			M23 = Float( offset + 24 ),
			M24 = Float( offset + 28 ),
			M31 = Float( offset + 32 ),
			M32 = Float( offset + 36 ),
			M33 = Float( offset + 40 ),
			M34 = Float( offset + 44 ),
		};

		public string String( long offset, int maxLength = int.MaxValue )
		{
			Validate( offset, 1, 1, "string" );
			var span = data.AsSpan( (int)offset, (int)Math.Min( length - offset, maxLength ) );
			var end = span.IndexOf( (byte)0 );
			if ( end < 0 )
			{
				if ( maxLength == int.MaxValue )
					throw new InvalidDataException( "Unterminated MDL string." );
				end = span.Length;
			}
			return Encoding.Latin1.GetString( span[..end] );
		}

		/// <summary>A string addressed relative to its record; zero means none.</summary>
		public string RelativeString( long record, int offset ) => offset == 0 ? string.Empty : String( record + offset );
	}

	private static Image ReadImage( Stream stream )
	{
		if ( !stream.CanSeek )
			throw new InvalidDataException( "MDL parsing requires a seekable stream." );
		var size = stream.Length - stream.Position;
		if ( size < HeaderSize || size > 256 * 1024 * 1024 )
			throw new InvalidDataException( "Invalid MDL file size." );
		var data = new byte[(int)size];
		stream.ReadExactly( data );
		if ( BinaryPrimitives.ReadInt32LittleEndian( data ) != 0x54534449 )
			throw new InvalidDataException( "Not a MDL file." );
		var version = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 4 ) );
		if ( version != Version2531 )
			throw new InvalidDataException( $"Unsupported MDL version {version}; only Bloodlines models (version {Version2531}) are supported." );
		// The declared image is authoritative; some patch recompiles carry a trailing newline past it.
		var length = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( 140 ) );
		if ( length < HeaderSize || length > data.Length )
			throw new InvalidDataException( "Invalid MDL file length." );
		return new Image( data, length );
	}

	private static Header ReadHeader( Image image ) => new()
	{
		Version = image.Int( 4 ),
		Checksum = image.Int( 8 ),
		Name = image.String( 12, 128 ),
		Length = image.Int( 140 ),
		EyePosition = image.Vector( 156 ),
		IllumPosition = image.Vector( 168 ),
		HullMin = image.Vector( 180 ),
		HullMax = image.Vector( 192 ),
		ViewBbMin = image.Vector( 204 ),
		ViewBbMax = image.Vector( 216 ),
		Flags = image.Int( 228 ),
		NumBones = image.Int( 240 ),
		BoneIndex = image.Int( 244 ),
		NumHitBoxSets = image.Int( 256 ),
		HitBoxSetIndex = image.Int( 260 ),
		NumLocalAnims = image.Int( 264 ),
		LocalAnimIndex = image.Int( 268 ),
		NumLocalSeq = image.Int( 272 ),
		LocalSeqIndex = image.Int( 276 ),
		NumTextures = image.Int( 292 ),
		TextureIndex = image.Int( 296 ),
		NumCdTextures = image.Int( 300 ),
		CdTextureIndex = image.Int( 304 ),
		NumSkinRef = image.Int( 308 ),
		NumSkinFamilies = image.Int( 312 ),
		SkinIndex = image.Int( 316 ),
		NumBodyParts = image.Int( 320 ),
		BodyPartIndex = image.Int( 324 ),
		NumLocalAttachments = image.Int( 328 ),
		LocalAttachmentIndex = image.Int( 332 ),
		NumFlexDesc = image.Int( 344 ),
		FlexDescIndex = image.Int( 348 ),
		NumMouths = image.Int( 376 ),
		MouthIndex = image.Int( 380 ),
		SurfacePropIndex = image.Int( 392 ),
		NumIncludeModels = image.Int( 404 ),
		IncludeModelIndex = image.Int( 408 ),
		Contents = image.Int( 420 ),
	};

	/// <param name="stream">The MDL image.</param>
	/// <param name="tables">Normal tables for packed vertices, or null.</param>
	/// <param name="animationBank">Read only the skeleton and animations, as for an <c>$includemodel</c> bank.</param>
	public MdlFile( Stream stream, StudioRenderTables tables, bool animationBank = false )
	{
		var image = _image = ReadImage( stream );
		_header = ReadHeader( image );

		image.Validate( _header.BoneIndex, _header.NumBones, BoneStride, "bone" );
		image.Validate( _header.TextureIndex, _header.NumTextures, TextureStride, "texture" );
		image.Validate( _header.CdTextureIndex, _header.NumCdTextures, 4, "texture search path" );
		image.Validate( _header.BodyPartIndex, _header.NumBodyParts, BodyPartStride, "body part" );
		image.Validate( _header.LocalAttachmentIndex, _header.NumLocalAttachments, AttachmentStride, "attachment" );
		image.Validate( _header.FlexDescIndex, _header.NumFlexDesc, FlexDescStride, "flex descriptor" );
		image.Validate( _header.HitBoxSetIndex, _header.NumHitBoxSets, HitboxSetStride, "hitbox set" );
		image.Validate( _header.MouthIndex, _header.NumMouths, MouthStride, "mouth" );

		// The surface property is a file-relative offset to the head of the string pool.
		SurfaceProperty = _header.SurfacePropIndex > 0 && _header.SurfacePropIndex < image.Length
			? image.String( _header.SurfacePropIndex ) : string.Empty;

		(_skinFamilies, _skinFamilyCount, _skinRefCount) = ReadSkinTable( image );
		_defaultSkin = _skinFamilyCount > 0 ? _skinFamilies.AsSpan( 0, _skinRefCount ).ToArray() : [];

		_materialNames = new string[_header.NumTextures];
		for ( var i = 0; i < _materialNames.Length; i++ )
		{
			var record = _header.TextureIndex + (long)i * TextureStride;
			_materialNames[i] = image.RelativeString( record, image.Int( record ) ).Replace( '\\', '/' ) + ".vmt";
		}

		// Search path entries are file-relative offsets.
		_materialPaths = new string[_header.NumCdTextures];
		for ( var i = 0; i < _materialPaths.Length; i++ )
			_materialPaths[i] = image.String( image.Int( _header.CdTextureIndex + (long)i * 4 ) ).Replace( '\\', '/' );

		_bones = new StudioBone[_header.NumBones];
		_boneNames = new string[_header.NumBones];
		_boneSurfaceProperties = new string[_header.NumBones];
		for ( var i = 0; i < _bones.Length; i++ )
		{
			var record = _header.BoneIndex + (long)i * BoneStride;
			_boneNames[i] = image.RelativeString( record, image.Int( record ) );
			_bones[i] = new StudioBone
			{
				Parent = image.Int( record + 4 ),
				Position = image.Vector( record + 32 ),
				Quaternion = new Rotation( image.Float( record + 44 ), image.Float( record + 48 ), image.Float( record + 52 ), image.Float( record + 56 ) ),
				PositionScale = image.Vector( record + 60 ),
				RotationScale = image.Vector4( record + 72 ),
				PoseToBone = image.Matrix( record + 88 ),
				Flags = image.Int( record + 136 ),
				ProcType = image.Int( record + 140 ),
				ProcIndex = image.Int( record + 144 ),
				PhysicsBone = image.Int( record + 148 ),
				Contents = image.Int( record + 156 ),
			};
			var surface = image.RelativeString( record, image.Int( record + 152 ) );
			_boneSurfaceProperties[i] = string.IsNullOrWhiteSpace( surface ) ? SurfaceProperty : surface;
		}

		_attachments = new StudioAttachment[_header.NumLocalAttachments];
		_attachmentNames = new string[_header.NumLocalAttachments];
		for ( var i = 0; i < _attachments.Length; i++ )
		{
			var record = _header.LocalAttachmentIndex + (long)i * AttachmentStride;
			_attachmentNames[i] = image.RelativeString( record, image.Int( record ) );
			_attachments[i] = new StudioAttachment
			{
				Flags = image.Int( record + 4 ),
				LocalBone = image.Int( record + 8 ),
				Local = image.Matrix( record + 12 ),
			};
		}

		_flexNames = new string[_header.NumFlexDesc];
		for ( var i = 0; i < _flexNames.Length; i++ )
		{
			var record = _header.FlexDescIndex + (long)i * FlexDescStride;
			_flexNames[i] = image.RelativeString( record, image.Int( record ) );
		}

		ReadFlexRig( image );
		_mouths = ReadMouths( image );
		_hitboxSets = ReadHitboxSets( image );
		ReadAnimations( image, out _animations, out _sequences, out _includeModels );

		_bodyParts = new StudioBodyPart[animationBank ? 0 : _header.NumBodyParts];
		_bodyPartNames = new string[_bodyParts.Length];
		var models = new List<StudioModel>();
		var meshes = new List<StudioMesh>();
		var eyeballs = new List<StudioEyeball>();
		var flexes = new List<StudioFlex>();
		var vertAnims = new List<StudioVertAnim>();
		var vertices = new List<StudioVertex>();
		var tangents = new List<Vector4>();
		for ( var partIndex = 0; partIndex < _bodyParts.Length; partIndex++ )
		{
			var record = _header.BodyPartIndex + (long)partIndex * BodyPartStride;
			_bodyPartNames[partIndex] = image.RelativeString( record, image.Int( record ) );
			var part = new StudioBodyPart { NumModels = image.Int( record + 4 ), Base = image.Int( record + 8 ), ModelIndex = models.Count };
			var modelBase = record + image.Int( record + 12 );
			image.Validate( modelBase, part.NumModels, ModelStride, "model" );
			for ( var modelIndex = 0; modelIndex < part.NumModels; modelIndex++ )
			{
				var modelRecord = modelBase + (long)modelIndex * ModelStride;
				var model = ReadModel( image, tables, modelRecord, modelIndex, meshes, eyeballs, flexes, vertAnims, vertices, tangents );
				models.Add( model );
			}
			_bodyParts[partIndex] = part;
		}

		_models = models.ToArray();
		_meshes = meshes.ToArray();
		_eyeballs = eyeballs.ToArray();
		_flexes = flexes.ToArray();
		_vertAnims = vertAnims.ToArray();
		_vertices = vertices.ToArray();
		_tangents = tangents.ToArray();
	}

	private (short[] Table, int Families, int References) ReadSkinTable( Image image )
	{
		// A few shipped models have an absent or unreadable table; the game then indexes textures directly.
		var families = _header.NumSkinFamilies;
		var references = _header.NumSkinRef;
		var count = (long)families * references;
		if ( families <= 0 || references <= 0 || count > ushort.MaxValue
			|| _header.SkinIndex < HeaderSize || count * 2 > image.Length - _header.SkinIndex )
			return ([], 0, 0);
		var table = new short[count];
		for ( var i = 0; i < table.Length; i++ )
		{
			table[i] = image.Short( _header.SkinIndex + (long)i * 2 );
			if ( table[i] < 0 || table[i] >= _header.NumTextures )
				return ([], 0, 0);
		}
		return (table, families, references);
	}

	private StudioModel ReadModel( Image image, StudioRenderTables tables, long record, int modelIndex,
		List<StudioMesh> meshes, List<StudioEyeball> eyeballs, List<StudioFlex> flexes, List<StudioVertAnim> vertAnims,
		List<StudioVertex> vertices, List<Vector4> tangents )
	{
		var model = new StudioModel
		{
			RecordOffset = record,
			Name = image.String( record, 128 ),
			NumMeshes = image.Int( record + 136 ),
			NumVertices = image.Int( record + 144 ),
			VertexType = (VertexListType)image.Int( record + 156 ),
			NumEyeBalls = image.Int( record + 192 ),
			MeshIndex = meshes.Count,
			EyeBallIndex = eyeballs.Count,
			VertexIndex = vertices.Count,
		};
		if ( model.NumVertices < 0 || model.NumVertices > Array.MaxLength - vertices.Count )
			throw new InvalidDataException( "Invalid MDL model vertex count." );

		ReadVertices( image, tables, record, model, vertices, tangents );

		var eyeballBase = record + image.Int( record + 196 );
		if ( model.NumEyeBalls > 0 )
			image.Validate( eyeballBase, model.NumEyeBalls, EyeballStride, "eyeball" );
		else if ( model.NumEyeBalls < 0 )
			throw new InvalidDataException( "Invalid MDL eyeball count." );
		for ( var i = 0; i < model.NumEyeBalls; i++ )
		{
			var eyeRecord = eyeballBase + (long)i * EyeballStride;
			var eye = new StudioEyeball
			{
				Bone = image.Int( eyeRecord + 4 ),
				Origin = image.Vector( eyeRecord + 8 ),
				ZOffset = image.Float( eyeRecord + 20 ),
				Radius = image.Float( eyeRecord + 24 ),
				Up = image.Vector( eyeRecord + 28 ),
				Forward = image.Vector( eyeRecord + 40 ),
				IrisScale = image.Float( eyeRecord + 60 ),
				UpperFlexDesc = [image.Int( eyeRecord + 68 ), image.Int( eyeRecord + 72 ), image.Int( eyeRecord + 76 )],
				LowerFlexDesc = [image.Int( eyeRecord + 80 ), image.Int( eyeRecord + 84 ), image.Int( eyeRecord + 88 )],
				UpperTarget = [image.Float( eyeRecord + 92 ), image.Float( eyeRecord + 96 ), image.Float( eyeRecord + 100 )],
				LowerTarget = [image.Float( eyeRecord + 104 ), image.Float( eyeRecord + 108 ), image.Float( eyeRecord + 112 )],
				UpperLidFlexDesc = image.Int( eyeRecord + 116 ),
				LowerLidFlexDesc = image.Int( eyeRecord + 120 ),
			};
			if ( eye.Bone < 0 || eye.Bone >= _header.NumBones
				|| !float.IsFinite( eye.Radius ) || eye.Radius <= 0
				|| !float.IsFinite( eye.IrisScale ) || eye.IrisScale <= 0
				|| !float.IsFinite( eye.ZOffset ) || !IsFinite( eye.Origin )
				|| !IsFinite( eye.Up ) || !IsFinite( eye.Forward ) )
				throw new InvalidDataException( "Invalid MDL eyeball projection." );
			eyeballs.Add( eye );
		}

		var meshBase = record + image.Int( record + 140 );
		image.Validate( meshBase, model.NumMeshes, MeshStride, "mesh" );
		var materialCount = _defaultSkin.Length > 0 ? _skinRefCount : _header.NumTextures;
		for ( var meshIndex = 0; meshIndex < model.NumMeshes; meshIndex++ )
		{
			var meshRecord = meshBase + (long)meshIndex * MeshStride;
			var mesh = new StudioMesh
			{
				Material = image.Int( meshRecord ),
				ModelIndex = modelIndex,
				NumVertices = image.Int( meshRecord + 8 ),
				VertexOffset = image.Int( meshRecord + 12 ),
				NumFlexes = image.Int( meshRecord + 16 ),
				MaterialType = image.Int( meshRecord + 24 ),
				MaterialParam = image.Int( meshRecord + 28 ),
				Center = image.Vector( meshRecord + 36 ),
			};
			if ( mesh.NumVertices < 0 || mesh.VertexOffset < 0 || mesh.VertexOffset > model.NumVertices - mesh.NumVertices )
				throw new InvalidDataException( "MDL mesh vertices are outside their model." );
			if ( mesh.Material < 0 || mesh.Material >= materialCount )
				throw new InvalidDataException( "MDL mesh references an invalid material." );
			if ( mesh.MaterialType == 1 && (mesh.MaterialParam < 0 || mesh.MaterialParam >= model.NumEyeBalls) )
				throw new InvalidDataException( "MDL eye mesh references an invalid eyeball." );

			mesh.FlexIndex = flexes.Count;
			var flexBase = meshRecord + image.Int( meshRecord + 20 );
			image.Validate( flexBase, mesh.NumFlexes, FlexStride, "flex" );
			for ( var flexIndex = 0; flexIndex < mesh.NumFlexes; flexIndex++ )
				flexes.Add( ReadFlex( image, tables, flexBase + (long)flexIndex * FlexStride, mesh, vertAnims ) );
			meshes.Add( mesh );
		}
		return model;
	}

	private StudioFlex ReadFlex( Image image, StudioRenderTables tables, long record, StudioMesh mesh, List<StudioVertAnim> vertAnims )
	{
		var flex = new StudioFlex
		{
			FlexDesc = image.Int( record ),
			Target0 = image.Float( record + 4 ),
			Target1 = image.Float( record + 8 ),
			Target2 = image.Float( record + 12 ),
			Target3 = image.Float( record + 16 ),
			VertIndex = vertAnims.Count,
		};
		if ( flex.FlexDesc < 0 || flex.FlexDesc >= _header.NumFlexDesc )
			throw new InvalidDataException( "MDL flex references an invalid descriptor." );

		// Compressed deltas store directions into the StudioRender table; without it the flex has no shape.
		var count = image.Int( record + 20 );
		var type = image.Int( record + 28 );
		if ( tables is null || count <= 0 )
			return flex;
		var stride = type switch
		{
			1 => 8,
			0 => 20,
			_ => throw new InvalidDataException( $"Unsupported MDL vertex animation type {type}." )
		};
		var deltaBase = record + image.Int( record + 24 );
		image.Validate( deltaBase, count, stride, "vertex animation" );
		for ( var i = 0; i < count; i++ )
		{
			var delta = deltaBase + (long)i * stride;
			var anim = new StudioVertAnim { Index = image.UShort( delta ) };
			if ( anim.Index >= mesh.NumVertices )
				throw new InvalidDataException( "MDL flex vertex is outside its mesh." );
			if ( type == 1 )
			{
				if ( !tables.TryGetPackedNormal( image.UShort( delta + 2 ), out var direction )
					|| !tables.TryGetPackedNormal( image.UShort( delta + 4 ), out var normalDirection ) )
					throw new InvalidDataException( "MDL flex direction is outside the normal table." );
				anim.PositionDelta = direction * (image.Byte( delta + 6 ) / 255f * 8f);
				anim.NormalDelta = normalDirection * (image.Byte( delta + 7 ) / 255f * 2f);
			}
			else
			{
				if ( !tables.TryGetPackedNormal( image.UShort( delta + 16 ), out var normalDirection ) )
					throw new InvalidDataException( "MDL flex direction is outside the normal table." );
				anim.PositionDelta = image.Vector( delta + 4 );
				anim.NormalDelta = normalDirection * (image.Byte( delta + 18 ) / 255f * 2f);
			}
			vertAnims.Add( anim );
			flex.NumVerts++;
		}
		return flex;
	}

	private StudioMouth[] ReadMouths( Image image )
	{
		var mouths = new StudioMouth[_header.NumMouths];
		for ( var i = 0; i < mouths.Length; i++ )
		{
			var record = _header.MouthIndex + (long)i * MouthStride;
			var mouth = mouths[i] = new StudioMouth
			{
				Bone = image.Int( record ),
				Forward = image.Vector( record + 4 ),
				FlexDesc = image.Int( record + 16 ),
			};
			if ( mouth.Bone < 0 || mouth.Bone >= _header.NumBones )
				throw new InvalidDataException( "MDL mouth references an invalid bone." );
			if ( mouth.FlexDesc < 0 || mouth.FlexDesc >= _header.NumFlexDesc )
				throw new InvalidDataException( "MDL mouth references an invalid flex descriptor." );
			if ( !IsFinite( mouth.Forward ) || mouth.Forward.LengthSquared < 1e-12f )
				throw new InvalidDataException( "MDL mouth has an invalid forward vector." );
		}
		return mouths;
	}

	private StudioHitboxSet[] ReadHitboxSets( Image image )
	{
		var sets = new StudioHitboxSet[_header.NumHitBoxSets];
		for ( var setIndex = 0; setIndex < sets.Length; setIndex++ )
		{
			// Set names and hitbox arrays are relative to the set record.
			var record = _header.HitBoxSetIndex + (long)setIndex * HitboxSetStride;
			var name = image.RelativeString( record, image.Int( record ) );
			var count = image.Int( record + 4 );
			var hitboxBase = record + image.Int( record + 8 );
			image.Validate( hitboxBase, count, HitboxStride, "hitbox" );
			var hitboxes = new StudioHitbox[count];
			for ( var i = 0; i < count; i++ )
			{
				var hitbox = hitboxBase + (long)i * HitboxStride;
				var bone = image.Int( hitbox );
				var min = image.Vector( hitbox + 8 );
				var max = image.Vector( hitbox + 20 );
				if ( bone < 0 || bone >= _header.NumBones )
					throw new InvalidDataException( "MDL hitbox references an invalid bone." );
				if ( !IsFinite( min ) || !IsFinite( max ) || min.x > max.x || min.y > max.y || min.z > max.z )
					throw new InvalidDataException( "MDL hitbox bounds are non-finite or inverted." );
				hitboxes[i] = new StudioHitbox( string.Empty, bone, image.Int( hitbox + 4 ), min, max );
			}
			sets[setIndex] = new StudioHitboxSet( name, Array.AsReadOnly( hitboxes ) );
		}
		return sets;
	}
}
