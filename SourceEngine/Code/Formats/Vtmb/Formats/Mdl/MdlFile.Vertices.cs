using System;
using System.IO;

namespace Source1.Vtmb;

internal sealed partial class MdlFile
{
	/// <summary>
	/// Decode a model's embedded vertex list. Positions stay in Source inches. Packed normals that
	/// cannot be resolved are left zero; the geometry builder derives those from the faces.
	/// </summary>
	private void ReadVertices( Image image, StudioRenderTables tables, long record, StudioModel model,
		List<StudioVertex> vertices, List<Vector4> tangents )
	{
		var count = model.NumVertices;
		if ( count == 0 )
			return;

		var stride = model.VertexType switch
		{
			VertexListType.Skinned => 44,
			VertexListType.Unskinned => 12,
			VertexListType.Compressed => 8,
			_ => throw new InvalidDataException( $"Unsupported MDL vertex list type {(int)model.VertexType}." )
		};
		var vertexBase = record + image.Int( record + 148 );
		image.Validate( vertexBase, count, stride, "vertex" );

		// Unskinned and compressed vertices de-quantize through the model's own offset and scale.
		var offset = image.Vector( record + 160 );
		var scale = image.Vector( record + 172 );
		if ( model.VertexType != VertexListType.Skinned && (!IsFinite( offset ) || !IsFinite( scale )) )
			throw new InvalidDataException( "Invalid MDL vertex quantization." );
		var rigid = new StudioBoneWeight { Weight0 = 1, NumBones = (byte)(_header.NumBones > 0 ? 1 : 0) };

		vertices.EnsureCapacity( vertices.Count + count );
		for ( var i = 0; i < count; i++ )
		{
			var vertex = vertexBase + (long)i * stride;
			StudioVertex result;
			switch ( model.VertexType )
			{
				case VertexListType.Skinned:
					result = new StudioVertex
					{
						BoneWeights = ReadBoneWeights( image, vertex ),
						Position = image.Vector( vertex + 12 ),
						Normal = image.Vector( vertex + 24 ),
						TexCoordX = image.Float( vertex + 36 ),
						TexCoordY = image.Float( vertex + 40 ),
					};
					break;
				case VertexListType.Unskinned:
					result = new StudioVertex
					{
						BoneWeights = rigid,
						Position = offset + new Vector3( image.UShort( vertex ), image.UShort( vertex + 2 ), image.UShort( vertex + 4 ) ) * scale,
						Normal = tables is not null && tables.TryGetPackedNormal( image.UShort( vertex + 6 ), out var packed ) ? packed : default,
						TexCoordX = image.UShort( vertex + 8 ) / 65535f,
						TexCoordY = image.UShort( vertex + 10 ) / 65535f,
					};
					break;
				default:
					result = new StudioVertex
					{
						BoneWeights = rigid,
						Position = offset + new Vector3( image.Byte( vertex ), image.Byte( vertex + 1 ), image.Byte( vertex + 2 ) ) / 255f * scale,
						Normal = tables is not null && tables.TryGetCompressedNormal( image.Byte( vertex + 3 ), out var compressed ) ? compressed : default,
						TexCoordX = image.UShort( vertex + 4 ) / 65535f,
						TexCoordY = image.UShort( vertex + 6 ) / 65535f,
					};
					break;
			}
			if ( !IsFinite( result.Position ) || !float.IsFinite( result.TexCoordX ) || !float.IsFinite( result.TexCoordY ) )
				throw new InvalidDataException( "Model vertex contains a non-finite position or texture coordinate." );
			if ( !IsFinite( result.Normal ) )
				result.Normal = default;
			vertices.Add( result );
		}

		var tangentIndex = image.Int( record + 152 );
		var tangentBase = record + tangentIndex;
		var hasTangents = tangentIndex > 0 && tangentBase + (long)count * 16 <= image.Length;
		tangents.EnsureCapacity( tangents.Count + count );
		for ( var i = 0; i < count; i++ )
		{
			var tangent = hasTangents ? image.Vector4( tangentBase + (long)i * 16 ) : default;
			if ( !float.IsFinite( tangent.x ) || !float.IsFinite( tangent.y ) || !float.IsFinite( tangent.z ) || !float.IsFinite( tangent.w ) )
				tangent = default;
			tangents.Add( tangent );
		}
	}

	/// <summary>
	/// Three weight bytes, an influence selector and four signed bone slots. The influence count is
	/// the selector modulo 5 (at least one) and the fourth weight is the remainder of 255.
	/// </summary>
	private StudioBoneWeight ReadBoneWeights( Image image, long vertex )
	{
		Span<int> weights = [image.Byte( vertex ), image.Byte( vertex + 1 ), image.Byte( vertex + 2 ), 0];
		weights[3] = Math.Max( 0, 255 - weights[0] - weights[1] - weights[2] );
		var count = Math.Max( 1, image.Byte( vertex + 3 ) % 5 );

		var result = new StudioBoneWeight();
		Span<ushort> bones = stackalloc ushort[4];
		Span<float> values = stackalloc float[4];
		var used = 0;
		var total = 0;
		for ( var i = 0; i < count; i++ )
		{
			var bone = image.Short( vertex + 4 + i * 2 );
			if ( weights[i] == 0 )
				continue;
			if ( bone < 0 || bone >= _header.NumBones )
				throw new InvalidDataException( "MDL vertex references an invalid bone." );
			bones[used] = (ushort)bone;
			values[used] = weights[i];
			total += weights[i];
			used++;
		}
		if ( used == 0 )
		{
			var bone = image.Short( vertex + 4 );
			if ( _header.NumBones > 0 && (bone < 0 || bone >= _header.NumBones) )
				throw new InvalidDataException( "MDL vertex references an invalid bone." );
			result.Bone0 = (ushort)Math.Max( (short)0, bone );
			result.Weight0 = 1;
			result.NumBones = (byte)(_header.NumBones > 0 ? 1 : 0);
			return result;
		}

		result.NumBones = (byte)used;
		result.Bone0 = bones[0];
		result.Bone1 = bones[1];
		result.Bone2 = bones[2];
		result.Bone3 = bones[3];
		result.Weight0 = values[0] / total;
		result.Weight1 = values[1] / total;
		result.Weight2 = values[2] / total;
		result.Weight3 = values[3] / total;
		return result;
	}
}
