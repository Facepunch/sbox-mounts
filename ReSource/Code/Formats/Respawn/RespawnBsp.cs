using System;
using System.Buffers.Binary;

namespace Respawn;

/// <summary>
/// Shared rBSP entity/vector parsing and light/prop data structs used by Apex Legends maps.
/// </summary>
internal static class RespawnBsp
{
	public readonly record struct WorldLight( Vector3 Origin, Vector3 Intensity, Vector3 Normal, int Type, float StopDot, float StopDot2,
		float Exponent, float Radius, float Linear, float Quadratic, int Flags );

	public const int PointLight = 1, SpotLight = 2, SunLight = 3, SkyAmbientLight = 5;

	public readonly record struct StaticProp( Vector3 Origin, Angles Angles, float Scale, int Model, byte Solid, int Skin );

	public static List<Dictionary<string, string>> ParseEntities( string text )
	{
		var entities = new List<Dictionary<string, string>>();
		Dictionary<string, string> current = null;
		var position = 0;
		string Token()
		{
			while ( position < text.Length && text[position] != '"' && text[position] != '{' && text[position] != '}' )
				position++;
			if ( position >= text.Length )
				return null;
			if ( text[position] != '"' )
				return text[position++].ToString();
			var end = text.IndexOf( '"', position + 1 );
			if ( end < 0 )
				return null;
			var token = text[(position + 1)..end];
			position = end + 1;
			return "\"" + token;
		}
		while ( Token() is { } token )
		{
			if ( token == "{" )
				current = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			else if ( token == "}" && current is not null )
			{
				entities.Add( current );
				current = null;
			}
			else if ( token[0] == '"' && current is not null && Token() is { } value && value[0] == '"' )
				current[token[1..]] = value[1..];
		}
		return entities;
	}

	internal static Vector3 ReadVector3( ReadOnlySpan<byte> data ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( data ),
		BinaryPrimitives.ReadSingleLittleEndian( data[4..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[8..] ) );

	internal static Vector2 ReadVector2( ReadOnlySpan<byte> data ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( data ),
		BinaryPrimitives.ReadSingleLittleEndian( data[4..] ) );
}
