using System;
using System.Runtime.CompilerServices;
using System.Text;

namespace Source1;

internal sealed partial class MdlFile
{
	private string ReadNullTerminatedString( Stream stream )
	{
		var builder = new StringBuilder();

		while ( stream.Position < _header.Length )
		{
			var c = stream.ReadByte();
			if ( c < 0 ) break;
			if ( c == 0 ) return builder.ToString();
			builder.Append( (char)c );
		}
		throw new InvalidDataException( "Unterminated MDL string." );
	}

	private void ValidateRange<T>( Stream stream, long offset, int count ) where T : unmanaged
	{
		LumpReader<T>.ValidateRange( stream, offset, count );
		if ( offset > _header.Length || (long)count * Unsafe.SizeOf<T>() > _header.Length - offset )
			throw new InvalidDataException( $"MDL {typeof( T ).Name} range exceeds the declared file length." );
	}

	private string ReadOptionalRelativeString( Stream stream, long start, int offset )
	{
		if ( offset == 0 )
			return string.Empty;
		ValidateRange<byte>( stream, start + offset, 1 );
		stream.Position = start + offset;
		return ReadNullTerminatedString( stream );
	}

	internal IEnumerable<string> ReadIncludedModels( Stream stream )
	{
		ValidateRange<long>( stream, _header.IncludeModelOffset, _header.NumIncludeModels );
		using var reader = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		for ( var i = 0; i < _header.NumIncludeModels; i++ )
		{
			var entry = _header.IncludeModelOffset + 8L * i;
			stream.Position = entry + 4;
			var path = ReadOptionalRelativeString( stream, entry, reader.ReadInt32() ).Replace( '\\', '/' );
			if ( path.StartsWith( "models/", StringComparison.OrdinalIgnoreCase ) && path.EndsWith( ".mdl", StringComparison.OrdinalIgnoreCase )
				&& !path.Contains( ':' ) && !path.Split( '/' ).Contains( ".." ) )
				yield return path;
		}
	}

	public MdlFile( Stream stream )
	{
		if ( !stream.CanSeek )
			throw new InvalidDataException( "MDL parsing requires a seekable stream." );
		_header = PeekVersion( stream ) == 53 ? ReadRespawnHeader( stream ) : LumpReader<Header>.ReadSingleFromStream( stream );

		if ( _header.Id != 0x54534449 ) throw new InvalidDataException( "Not a MDL file." );
		if ( (_header.Version < 44 || _header.Version > 49) && _header.Version != 53 )
			throw new InvalidDataException( $"Unsupported MDL version {_header.Version}." );
		if ( _header.Length < Unsafe.SizeOf<Header>() || _header.Length > stream.Length )
			throw new InvalidDataException( "Invalid MDL file length." );
		if ( !float.IsFinite( VertAnimFixedPointScale ) || VertAnimFixedPointScale <= 0 )
			throw new InvalidDataException( "Invalid MDL vertex animation scale." );

		if ( !IsRespawn )
		{
			ValidateRange<StudioTexture>( stream, _header.TextureIndex, _header.NumTextures );
			ValidateRange<StudioBone>( stream, _header.BoneIndex, _header.NumBones );
		}
		ValidateRange<int>( stream, _header.CdTextureIndex, _header.NumCdTextures );
		ValidateRange<StudioBodyPart>( stream, _header.BodyPartIndex, _header.NumBodyParts );
		ValidateRange<StudioAttachment>( stream, _header.LocalAttachmentIndex, _header.NumLocalAttachments );
		if ( _header.StudioHdr2Offset != 0 )
		{
			ValidateRange<int>( stream, (long)_header.StudioHdr2Offset + 8, 2 );
			stream.Position = (long)_header.StudioHdr2Offset + 8;
			Span<byte> attachment = stackalloc byte[4];
			stream.ReadExactly( attachment );
			IlluminationAttachment = BitConverter.ToInt32( attachment );
			stream.ReadExactly( attachment );
			float deflection = BitConverter.ToSingle( attachment );
			if ( deflection > 0 && deflection <= 1 ) MaxEyeDeflection = deflection;
			if ( IlluminationAttachment > _header.NumLocalAttachments )
				IlluminationAttachment = 0; // Movie models can omit the referenced attachment. Use their illumination position.
		}
		ValidateRange<StudioFlexDesc>( stream, _header.FlexDescOffset, _header.NumFlexDesc );
		_mouths = ReadMouths( stream );
		_hitboxSets = ReadHitboxSets( stream );
		SurfaceProperty = ReadOptionalRelativeString( stream, 0, _header.SurfacePropOffset );
		KeyValues = ReadKeyValues( stream );
		if ( _header.NumSkinRef < 0 || _header.NumSkinFamilies < 0 || (long)_header.NumSkinRef * _header.NumSkinFamilies > int.MaxValue )
			throw new InvalidDataException( "Invalid MDL skin table counts." );
		ValidateRange<short>( stream, _header.SkinIndex, _header.NumSkinRef * _header.NumSkinFamilies );
		stream.Seek( _header.SkinIndex, SeekOrigin.Begin );
		_skinFamilies = LumpReader<short>.ReadLumpFromStream( stream, _header.NumSkinFamilies * _header.NumSkinRef );
		_defaultSkin = _skinFamilies.AsSpan( 0, _header.NumSkinFamilies > 0 ? _header.NumSkinRef : 0 ).ToArray();
		foreach ( var material in _skinFamilies )
			if ( material < 0 || material >= _header.NumTextures )
				throw new InvalidDataException( "MDL skin references an invalid texture." );

		_materials = new StudioTexture[_header.NumTextures];
		_materialNames = new string[_header.NumTextures];

		if ( IsRespawn )
		{
			ReadRespawnTextures( stream );
		}
		else
		{
			stream.Seek( _header.TextureIndex, SeekOrigin.Begin );
			LumpReader<StudioTexture>.ReadLumpFromStream( stream, _header.NumTextures, ( index, tex ) =>
			{
				_materials[index] = tex;

				stream.Seek( tex.NameIndex, SeekOrigin.Current );
				_materialNames[index] = ReadNullTerminatedString( stream ).Replace( '\\', '/' ) + ".vmt";
			} );
		}

		_materialPaths = new string[_header.NumCdTextures];

		stream.Seek( _header.CdTextureIndex, SeekOrigin.Begin );
		LumpReader<int>.ReadLumpFromStream( stream, _header.NumCdTextures, ( index, cdTex ) =>
		{
			stream.Seek( cdTex, SeekOrigin.Begin );
			_materialPaths[index] = ReadNullTerminatedString( stream ).Replace( '\\', '/' );
		} );

		_bodyParts = new StudioBodyPart[_header.NumBodyParts];
		_bodyPartNames = new string[_header.NumBodyParts];

		var modelList = new List<StudioModel>();
		var meshList = new List<StudioMesh>();
		var eyeballList = new List<StudioEyeball>();
		var flexList = new List<StudioFlex>();
		var vertAnimRanges = new List<(long Offset, int MeshVertexCount)>();
		var vertAnimCount = 0;

		stream.Seek( _header.BodyPartIndex, SeekOrigin.Begin );
		LumpReader<StudioBodyPart>.ReadLumpFromStream( stream, _header.NumBodyParts, ( partIndex, part ) =>
		{
			var partPos = stream.Position;

			stream.Seek( partPos + part.NameIndex, SeekOrigin.Begin );
			_bodyPartNames[partIndex] = ReadNullTerminatedString( stream );

			stream.Seek( partPos + part.ModelIndex, SeekOrigin.Begin );
			ValidateRange<StudioModel>( stream, stream.Position, part.NumModels );

			part.ModelIndex = modelList.Count;

			LumpReader<StudioModel>.ReadLumpFromStream( stream, part.NumModels, ( modelIndex, model ) =>
			{
				var modelPos = stream.Position;
				if ( model.NumEyeBalls < 0 )
					throw new InvalidDataException( "Invalid MDL eyeball count." );
				var eyes = Array.Empty<StudioEyeball>();
				if ( model.NumEyeBalls > 0 )
				{
					ValidateRange<StudioEyeball>( stream, modelPos + model.EyeBallIndex, model.NumEyeBalls );
					stream.Position = modelPos + model.EyeBallIndex;
					eyes = LumpReader<StudioEyeball>.ReadLumpFromStream( stream, model.NumEyeBalls );
				}
				foreach ( var eye in eyes )
				{
					if ( eye.Bone < 0 || eye.Bone >= _header.NumBones
						|| !float.IsFinite( eye.Radius ) || eye.Radius <= 0
						|| !float.IsFinite( eye.IrisScale ) || eye.IrisScale <= 0
						|| !float.IsFinite( eye.ZOffset ) || !IsFinite( eye.Origin )
						|| !IsFinite( eye.Up ) || !IsFinite( eye.Forward ) )
						throw new InvalidDataException( "Invalid MDL eyeball projection." );
				}
				model.EyeBallIndex = eyeballList.Count;
				eyeballList.AddRange( eyes );
				stream.Seek( modelPos + model.MeshIndex, SeekOrigin.Begin );
				ValidateRange<StudioMesh>( stream, stream.Position, model.NumMeshes );
				if ( model.NumVertices < 0 )
					throw new InvalidDataException( "Invalid MDL model vertex count." );

				model.MeshIndex = meshList.Count;

				LumpReader<StudioMesh>.ReadLumpFromStream( stream, model.NumMeshes, ( meshIndex, mesh ) =>
				{
					var meshPos = stream.Position;
					if ( mesh.NumVertices < 0 || mesh.VertexOffset < 0 || mesh.VertexOffset > model.NumVertices - mesh.NumVertices )
						throw new InvalidDataException( "MDL mesh vertices are outside their model." );
					for ( var lod = 0; lod < 8; ++lod )
						if ( mesh.VertexData.NumLodVertices( lod ) < 0 || mesh.VertexData.NumLodVertices( lod ) > (lod == 0 ? mesh.NumVertices : mesh.VertexData.NumLodVertices( lod - 1 )) )
							throw new InvalidDataException( "Invalid MDL mesh LOD vertex count." );
					if ( mesh.Material < 0 || mesh.Material >= (_defaultSkin.Length > 0 ? _defaultSkin.Length : _header.NumTextures) )
						throw new InvalidDataException( "MDL mesh references an invalid material." );
					if ( mesh.MaterialType == 1 && (mesh.MaterialParam < 0 || mesh.MaterialParam >= model.NumEyeBalls) )
						throw new InvalidDataException( "MDL eye mesh references an invalid eyeball." );
					stream.Seek( meshPos + mesh.FlexIndex, SeekOrigin.Begin );
					ValidateRange<StudioFlex>( stream, stream.Position, mesh.NumFlexes );

					mesh.ModelIndex = modelIndex;
					mesh.FlexIndex = flexList.Count;
					meshList.Add( mesh );

					LumpReader<StudioFlex>.ReadLumpFromStream( stream, mesh.NumFlexes, ( flexIndex, flex ) =>
					{
						var flexPos = stream.Position;
						if ( flex.FlexDesc < 0 || flex.FlexDesc >= _header.NumFlexDesc )
							throw new InvalidDataException( "MDL flex references an invalid descriptor." );
						if ( flex.FlexPair < 0 || flex.FlexPair >= _header.NumFlexDesc )
							throw new InvalidDataException( "MDL flex references an invalid paired descriptor." );
						var vertexOffset = flexPos + flex.VertIndex;
						if ( flex.VertAnimType == StudioVertAnimType.Normal )
						{
							ValidateRange<StudioVertAnim>( stream, vertexOffset, flex.NumVerts );
						}
						else if ( flex.VertAnimType == StudioVertAnimType.Wrinkle )
						{
							ValidateRange<StudioVertAnimWrinkle>( stream, vertexOffset, flex.NumVerts );
						}
						else
							throw new InvalidDataException( "Unsupported MDL vertex animation type." );
						if ( flex.NumVerts > Array.MaxLength - vertAnimCount )
							throw new InvalidDataException( "MDL vertex animation count is too large." );

						flex.VertIndex = vertAnimCount;
						vertAnimCount += flex.NumVerts;
						flexList.Add( flex );
						vertAnimRanges.Add( (vertexOffset, mesh.NumVertices) );
					} );
				} );

				modelList.Add( model );
			} );

			_bodyParts[partIndex] = part;
		} );

		_models = modelList.ToArray();
		_eyeballs = eyeballList.ToArray();
		_meshes = meshList.ToArray();
		_flexes = flexList.ToArray();
		_vertAnims = vertAnimCount == 0 ? Array.Empty<StudioVertAnim>() : new StudioVertAnim[vertAnimCount];
		for ( var i = 0; i < _flexes.Length; ++i )
		{
			var flex = _flexes[i];
			var range = vertAnimRanges[i];
			stream.Position = range.Offset;
			var vertices = _vertAnims.AsSpan( flex.VertIndex, flex.NumVerts );
			if ( flex.VertAnimType == StudioVertAnimType.Normal )
			{
				LumpReader<StudioVertAnim>.ReadLumpFromStream( stream, flex.NumVerts ).CopyTo( vertices );
			}
			else
			{
				var wrinkles = LumpReader<StudioVertAnimWrinkle>.ReadLumpFromStream( stream, flex.NumVerts );
				for ( var vertex = 0; vertex < vertices.Length; ++vertex )
					vertices[vertex] = wrinkles[vertex].Vertex;
			}
			foreach ( var vertex in vertices )
				if ( vertex.Index >= range.MeshVertexCount )
					throw new InvalidDataException( "MDL flex vertex is outside its mesh." );
		}

		if ( IsRespawn )
		{
			_bones = new StudioBone[_header.NumBones];
		}
		else
		{
			stream.Position = _header.BoneIndex;
			_bones = LumpReader<StudioBone>.ReadLumpFromStream( stream, _header.NumBones );
		}
		_boneNames = new string[_bones.Length];
		_boneSurfaceProperties = new string[_bones.Length];
		// Respawn bones are larger and their procedural bones differ: they keep their bind pose.
		if ( IsRespawn )
			ReadRespawnBones( stream );
		List<BoneCorrection> corrections = null;
		List<SourceJiggleBone> springs = null;
		for ( var i = 0; i < (IsRespawn ? 0 : _bones.Length); i++ )
		{
			ref readonly var bone = ref _bones[i];
			var offset = (long)_header.BoneIndex + (long)i * Unsafe.SizeOf<StudioBone>();
			stream.Position = offset + bone.NameIndex;
			_boneNames[i] = ReadNullTerminatedString( stream );
			var surface = ReadOptionalRelativeString( stream, offset, bone.SurfacePropIndex );
			_boneSurfaceProperties[i] = string.IsNullOrWhiteSpace( surface ) ? SurfaceProperty : surface;

			if ( (bone.Flags & 0x04) != 0 && bone.ProcType == 2 && bone.ProcIndex != 0
				&& ReadQuaternionBone( stream, offset + bone.ProcIndex, i ) is { } correction )
				(corrections ??= []).Add( correction );
			if ( (bone.Flags & 0x04) != 0 && bone.ProcType == 5 && bone.ProcIndex != 0
				&& ReadJiggleBone( stream, offset + bone.ProcIndex, _boneNames[i] ) is { } spring )
				(springs ??= []).Add( spring );
		}
		QuaternionBones = corrections?.ToArray() ?? [];
		JiggleBones = springs?.ToArray() ?? [];

		_attachments = new StudioAttachment[_header.NumLocalAttachments];
		_attachmentNames = new string[_header.NumLocalAttachments];

		stream.Seek( _header.LocalAttachmentIndex, SeekOrigin.Begin );
		LumpReader<StudioAttachment>.ReadLumpFromStream( stream, _header.NumLocalAttachments, ( attachmentIndex, attachment ) =>
		{
			var pos = stream.Position;
			stream.Seek( pos + attachment.NameIndex, SeekOrigin.Begin );
			_attachmentNames[attachmentIndex] = ReadNullTerminatedString( stream );
			stream.Seek( pos, SeekOrigin.Begin );

			_attachments[attachmentIndex] = attachment;
		} );

		_flexNames = new string[_header.NumFlexDesc];

		stream.Seek( _header.FlexDescOffset, SeekOrigin.Begin );
		LumpReader<StudioFlexDesc>.ReadLumpFromStream( stream, _header.NumFlexDesc, ( flexDescIndex, flexDesc ) =>
		{
			var pos = stream.Position;
			stream.Seek( pos + flexDesc.FACSindex, SeekOrigin.Begin );
			_flexNames[flexDescIndex] = ReadNullTerminatedString( stream );
			stream.Seek( pos, SeekOrigin.Begin );
		} );

		FlexRules = ReadFlexRules( stream );
	}
}
