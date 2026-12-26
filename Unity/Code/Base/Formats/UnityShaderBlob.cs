using System.Buffers.Binary;

namespace Unity;

/// <summary>Compressed shader-program data owned by a player's serialized Unity Shader asset.</summary>
internal sealed record UnityShaderBlob( uint[] Platforms, uint[][] Offsets, uint[][] CompressedLengths,
	uint[][] DecompressedLengths, byte[] CompressedBytes, Dictionary<string, object> ParsedForm )
{
	public static UnityShaderBlob Read( ObjectRef shader )
	{
		if ( shader.IsNull || shader.Class != ClassId.Shader )
			throw new InvalidDataException( "Expected a serialized Unity Shader object." );

		var tree = shader.File.Fields.ShaderTree ?? throw new InvalidDataException( "Unity Shader type tree is unavailable." );
		var reader = shader.Open();
		uint[] platforms = [];
		uint[][] offsets = [];
		uint[][] compressed = [];
		uint[][] decompressed = [];
		byte[] blob = [];
		Dictionary<string, object> parsedForm = [];

		foreach ( var field in tree.Children )
		{
			switch ( field.Name )
			{
				case "platforms":
					platforms = ReadUIntArray( field, reader );
					break;
				case "m_ParsedForm":
					parsedForm = Value( field, reader ) as Dictionary<string, object>
						?? throw new InvalidDataException( "Malformed Unity Shader parsed form." );
					break;
				case "offsets":
					offsets = ReadUIntArrays( field, reader );
					break;
				case "compressedLengths":
					compressed = ReadUIntArrays( field, reader );
					break;
				case "decompressedLengths":
					decompressed = ReadUIntArrays( field, reader );
					break;
				case "compressedBlob":
					blob = ReadBytes( field, reader );
					break;
				default:
					Skip( field, reader );
					break;
			}
		}

		return new( platforms, offsets, compressed, decompressed, blob, parsedForm );
	}

	/// <summary>
	/// Decompress a platform's local program blobs, then carve out its DXBC containers.
	/// The resulting bytecode is transient input to the local runtime shader compiler.
	/// </summary>
	public IReadOnlyList<UnityDxbcProgram> ExtractDxbcPrograms()
	{
		var result = new List<UnityDxbcProgram>();
		int platformCount = Math.Min( Platforms.Length, Math.Min( Offsets.Length,
			Math.Min( CompressedLengths.Length, DecompressedLengths.Length ) ) );

		for ( int platform = 0; platform < platformCount; platform++ )
		{
			var payload = DecodePlatform( platform );
			foreach ( var (blobIndex, dxbc) in FindDxbc( payload ) )
				result.Add( new UnityDxbcProgram( Platforms[platform], blobIndex, dxbc ) );
		}

		return result;
	}

	/// <summary>Material cbuffer registers from Unity's serialized shader metadata.</summary>
	public UnityShaderMaterialConstants MaterialRegisters( MaterialData material )
	{
		if ( !ParsedForm.TryGetValue( "m_SubShaders", out var subShadersValue )
			|| subShadersValue is not List<object> { Count: > 0 } subShaders
			|| subShaders[0] is not Dictionary<string, object> subShader
			|| !subShader.TryGetValue( "m_Passes", out var passesValue )
			|| passesValue is not List<object> { Count: > 0 } passes
			|| passes[0] is not Dictionary<string, object> pass
			|| !pass.TryGetValue( "m_NameIndices", out var nameValues )
			|| nameValues is not List<object> namePairs )
			return null;

		var names = new Dictionary<int, string>();
		foreach ( var pairValue in namePairs )
		{
			if ( pairValue is not Dictionary<string, object> pair
				|| pair.GetValueOrDefault( "first" ) is not string name
				|| pair.GetValueOrDefault( "second" ) is not { } indexValue )
				continue;
			names[Convert.ToInt32( indexValue )] = name;
		}

		if ( pass.GetValueOrDefault( "progFragment" ) is not Dictionary<string, object> fragment
			|| fragment.GetValueOrDefault( "m_CommonParameters" ) is not Dictionary<string, object> common
			|| common.GetValueOrDefault( "m_ConstantBuffers" ) is not List<object> buffers
			|| !ParsedForm.TryGetValue( "m_PropInfo", out var propertyInfoValue )
			|| propertyInfoValue is not Dictionary<string, object> propertyInfo
			|| propertyInfo.GetValueOrDefault( "m_Props" ) is not List<object> properties )
			return null;

		var defaults = new Dictionary<string, Dictionary<string, object>>( StringComparer.Ordinal );
		foreach ( var propertyValue in properties )
			if ( propertyValue is Dictionary<string, object> property
				&& property.GetValueOrDefault( "m_Name" ) is string propertyName )
				defaults[propertyName] = property;

		// In this Unity layout, the cbuffer list follows the register declarations;
		// bindings listed explicitly by Unity override that order when present.
		var bindingRegisters = new Dictionary<int, int>();
		if ( common.GetValueOrDefault( "m_ConstantBufferBindings" ) is List<object> bindings )
		{
			foreach ( var bindingValue in bindings )
			{
				if ( bindingValue is not Dictionary<string, object> binding
					|| binding.GetValueOrDefault( "m_NameIndex" ) is not { } nameIndex
					|| binding.GetValueOrDefault( "m_Index" ) is not { } register )
					continue;
				bindingRegisters[Convert.ToInt32( nameIndex )] = Convert.ToInt32( register );
			}
		}

		var output = new Dictionary<int, Vector4>();
		int? materialBuffer = null;
		for ( int bufferIndex = 0; bufferIndex < buffers.Count; bufferIndex++ )
		{
			if ( buffers[bufferIndex] is not Dictionary<string, object> buffer
				|| buffer.GetValueOrDefault( "m_NameIndex" ) is not { } bufferNameIndex
				|| !names.TryGetValue( Convert.ToInt32( bufferNameIndex ), out var bufferName )
				|| bufferName != "UnityPerMaterial"
				|| buffer.GetValueOrDefault( "m_VectorParams" ) is not List<object> parameters )
				continue;

			int registerBase = bindingRegisters.GetValueOrDefault( Convert.ToInt32( bufferNameIndex ), bufferIndex );
			materialBuffer = registerBase;
			var values = new Dictionary<int, float[]>();
			foreach ( var parameterValue in parameters )
			{
				if ( parameterValue is not Dictionary<string, object> parameter
					|| parameter.GetValueOrDefault( "m_NameIndex" ) is not { } parameterNameIndex
					|| !names.TryGetValue( Convert.ToInt32( parameterNameIndex ), out var parameterName )
					|| parameter.GetValueOrDefault( "m_Index" ) is not { } offsetValue )
					continue;

				int byteOffset = Convert.ToInt32( offsetValue );
				int register = byteOffset / 16;
				int lane = (byteOffset % 16) / 4;
				int dimension = Math.Clamp( Convert.ToInt32( parameter.GetValueOrDefault( "m_Dim" ) ?? 4 ), 1, 4 );
				if ( !values.TryGetValue( register, out var vector ) ) values[register] = vector = new float[4];
				var source = PropertyValue( material, defaults.GetValueOrDefault( parameterName ), parameterName );
				for ( int component = 0; component < dimension && lane + component < 4; component++ )
					vector[lane + component] = source[component];
			}

			foreach ( var (register, vector) in values )
				output[register] = new Vector4( vector[0], vector[1], vector[2], vector[3] );
		}

		return materialBuffer is int index ? new UnityShaderMaterialConstants( index, output ) : null;
	}

	public IReadOnlyList<UnityShaderTextureProperty> TextureProperties()
	{
		if ( !ParsedForm.TryGetValue( "m_PropInfo", out var infoValue )
			|| infoValue is not Dictionary<string, object> info
			|| info.GetValueOrDefault( "m_Props" ) is not List<object> properties )
			return [];

		var result = new List<UnityShaderTextureProperty>();
		foreach ( var value in properties )
		{
			if ( value is not Dictionary<string, object> property
				|| property.GetValueOrDefault( "m_Type" ) is not { } type
				|| Convert.ToInt32( type ) != 4
				|| property.GetValueOrDefault( "m_Name" ) is not string name
				|| property.GetValueOrDefault( "m_DefTexture" ) is not Dictionary<string, object> texture )
				continue;

			int dimension = Convert.ToInt32( texture.GetValueOrDefault( "m_TexDim" ) ?? 0 );
			string fallback = Convert.ToString( texture.GetValueOrDefault( "m_DefaultName" ) ?? "" );
			result.Add( new UnityShaderTextureProperty( name, dimension, fallback ) );
		}

		return result;
	}

	static float[] PropertyValue( MaterialData material, Dictionary<string, object> definition, string name )
	{
		var result = new float[4];
		if ( name.EndsWith( "_ST", StringComparison.Ordinal )
			&& material.Textures.TryGetValue( name[..^3], out var slot ) )
		{
			result[0] = slot.Scale.x;
			result[1] = slot.Scale.y;
			result[2] = slot.Offset.x;
			result[3] = slot.Offset.y;
			return result;
		}

		if ( material.Colors.TryGetValue( name, out var color ) )
		{
			result[0] = color.r; result[1] = color.g; result[2] = color.b; result[3] = color.a;
			return result;
		}

		if ( material.Floats.TryGetValue( name, out var scalar ) )
		{
			result[0] = scalar;
			return result;
		}

		if ( definition is null ) return result;
		for ( int i = 0; i < 4; i++ )
			if ( definition.TryGetValue( $"m_DefValue[{i}]", out var bits ) )
				result[i] = BitConverter.UInt32BitsToSingle( Convert.ToUInt32( bits ) );
		return result;
	}

	byte[] DecodePlatform( int platform )
	{
		var offsets = Offsets[platform];
		var packedLengths = CompressedLengths[platform];
		var rawLengths = DecompressedLengths[platform];
		int chunks = Math.Min( offsets.Length, Math.Min( packedLengths.Length, rawLengths.Length ) );

		long total = 0;
		for ( int i = 0; i < chunks; i++ )
		{
			uint packed = packedLengths[i];
			uint raw = rawLengths[i];
			if ( raw > 64 << 20 || packed > CompressedBytes.Length )
				throw new InvalidDataException( "Oversized Unity shader program blob." );
			total = checked( total + raw );
		}
		if ( total > 128 << 20 ) throw new InvalidDataException( "Unity shader platform payload exceeds its size limit." );

		var output = new byte[(int)total];
		int dest = 0;
		for ( int i = 0; i < chunks; i++ )
		{
			int offset = checked((int)offsets[i]);
			int packed = checked((int)packedLengths[i]);
			int raw = checked((int)rawLengths[i]);
			if ( offset < 0 || packed < 0 || raw < 0 || offset > CompressedBytes.Length - packed )
				throw new InvalidDataException( "Unity shader blob range is outside compressed data." );

			if ( packed == raw )
				CompressedBytes.AsSpan( offset, packed ).CopyTo( output.AsSpan( dest, raw ) );
			else
			{
				int written = Sandbox.Compression.LZ4.DecompressBlock(
					CompressedBytes.AsSpan( offset, packed ), output.AsSpan( dest, raw ) );
				if ( written != raw )
					throw new InvalidDataException( $"Unity shader LZ4 block expanded to {written} bytes, expected {raw}." );
			}

			dest += raw;
		}

		return output;
	}

	static List<(int BlobIndex, byte[] Bytecode)> FindDxbc( byte[] payload )
	{
		var result = new List<(int BlobIndex, byte[] Bytecode)>();
		if ( payload.Length < 8 ) return result;
		int count = BinaryPrimitives.ReadInt32LittleEndian( payload );
		if ( count is <= 0 or > 8192 || 4L + count * 12L > payload.Length ) return result;

		for ( int index = 0; index < count; index++ )
		{
			int table = 4 + index * 12;
			int start = BinaryPrimitives.ReadInt32LittleEndian( payload.AsSpan( table, 4 ) );
			int size = BinaryPrimitives.ReadInt32LittleEndian( payload.AsSpan( table + 4, 4 ) );
			if ( start < 0 || size < 0x20 || start > payload.Length - size ) continue;

			int end = start + size;
			for ( int at = start; at + 0x20 <= end; at++ )
			{
				if ( !payload.AsSpan( at, 4 ).SequenceEqual( "DXBC"u8 ) ) continue;
				int length = DxbcLength( payload, at, end );
				if ( length == 0 ) continue;
				result.Add( (index, payload.AsSpan( at, length ).ToArray()) );
				at += length - 1;
			}
		}

		return result;
	}

	static int DxbcLength( byte[] data, int start, int end )
	{
		int total = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + 0x18, 4 ) );
		int chunks = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + 0x1C, 4 ) );
		if ( total < 0x40 || total > end - start || chunks is <= 0 or > 16 || 0x20L + chunks * 4L > total )
			return 0;

		for ( int i = 0; i < chunks; i++ )
		{
			int offset = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( start + 0x20 + i * 4, 4 ) );
			if ( offset < 0 || offset > total - 8 ) return 0;
		}

		return total;
	}

	public sealed record UnityDxbcProgram( uint Platform, int BlobIndex, byte[] Bytecode );

	static uint[] ReadUIntArray( TypeTreeNode node, ObjectReader reader )
	{
		var values = ArrayValue( node, reader ) as List<object>
			?? throw new InvalidDataException( $"Expected an array in Unity Shader field '{node.Name}'." );
		return values.Select( Convert.ToUInt32 ).ToArray();
	}

	static uint[][] ReadUIntArrays( TypeTreeNode node, ObjectReader reader )
	{
		var values = ArrayValue( node, reader ) as List<object>
			?? throw new InvalidDataException( $"Expected a nested array in Unity Shader field '{node.Name}'." );

		return values.Select( item =>
		{
			var array = item as List<object>
				?? throw new InvalidDataException( $"Expected a nested array in Unity Shader field '{node.Name}'." );
			return array.Select( Convert.ToUInt32 ).ToArray();
		} ).ToArray();
	}

	static byte[] ReadBytes( TypeTreeNode node, ObjectReader reader )
	{
		var bytes = ArrayValue( node, reader ) as byte[]
			?? throw new InvalidDataException( $"Expected byte data in Unity Shader field '{node.Name}'." );
		return bytes;
	}

	static object ArrayValue( TypeTreeNode node, ObjectReader reader )
	{
		if ( node.Children.Count == 1 && node.Children[0].IsArray )
		{
			var value = ArrayValue( node.Children[0], reader );
			Align( node, reader );
			return value;
		}

		if ( !node.IsArray || node.Children.Count != 2 )
			throw new InvalidDataException( $"Unexpected Unity Shader array field '{node.Name}'." );

		var element = node.Children[1];
		int count = reader.Count();
		object result;

		if ( element.Size == 1 && element.Children.Count == 0 )
		{
			result = reader.Take( count ).ToArray();
		}
		else
		{
			var values = new List<object>( count );
			for ( int i = 0; i < count; i++ )
				values.Add( Value( element, reader ) );
			result = values;
		}

		Align( node, reader );
		return result;
	}

	static object Value( TypeTreeNode node, ObjectReader reader )
	{
		if ( node.IsString )
		{
			var value = reader.String();
			Align( node, reader );
			return value;
		}

		if ( node.IsArray || node.Children.Count == 1 && node.Children[0].IsArray )
			return ArrayValue( node, reader );

		if ( node.Children.Count > 0 )
		{
			var values = new Dictionary<string, object>( node.Children.Count, StringComparer.Ordinal );
			foreach ( var child in node.Children )
			{
				var value = Value( child, reader );
				if ( child.Name is { Length: > 0 } name ) values[name] = value;
			}
			Align( node, reader );
			return values;
		}

		if ( node.Size < 0 )
			throw new InvalidDataException( $"Unsupported Unity Shader type-tree field '{node.Name}'." );

		object scalar = node.Size switch
		{
			1 => reader.Byte(),
			2 => reader.UInt16(),
			4 => reader.UInt32(),
			8 => reader.Int64(),
			_ => reader.Take( node.Size ).ToArray()
		};
		Align( node, reader );
		return scalar;
	}

	static void Skip( TypeTreeNode node, ObjectReader reader )
	{
		if ( node.IsString )
		{
			reader.SkipBytes();
			Align( node, reader );
			return;
		}

		if ( node.IsArray || node.Children.Count == 1 && node.Children[0].IsArray )
		{
			SkipArray( node, reader );
			return;
		}

		if ( node.Children.Count > 0 )
		{
			foreach ( var child in node.Children )
				Skip( child, reader );
			Align( node, reader );
			return;
		}

		if ( node.Size < 0 )
			throw new InvalidDataException( $"Unsupported Unity Shader type-tree field '{node.Name}'." );

		reader.Skip( node.Size );
		Align( node, reader );
	}

	static void SkipArray( TypeTreeNode node, ObjectReader reader )
	{
		if ( !node.IsArray )
		{
			Skip( node.Children[0], reader );
			Align( node, reader );
			return;
		}

		if ( node.Children.Count != 2 )
			throw new InvalidDataException( $"Malformed Unity Shader array field '{node.Name}'." );

		var element = node.Children[1];
		int count = reader.Count();
		if ( element.Children.Count == 0 && element.Size >= 0 )
			reader.Skip( checked( count * element.Size ) );
		else
			for ( int i = 0; i < count; i++ )
				Skip( element, reader );

		Align( node, reader );
	}

	static void Align( TypeTreeNode node, ObjectReader reader )
	{
		if ( node.Align ) reader.Align();
	}
}

internal sealed record UnityShaderMaterialConstants( int BufferIndex, IReadOnlyDictionary<int, Vector4> Registers );
internal sealed record UnityShaderTextureProperty( string Name, int Dimension, string DefaultName );
