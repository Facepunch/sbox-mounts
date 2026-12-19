using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

/// <summary>Parsed Sith Engine ASCII .SPR sprite definition (misc/spr/*.spr).</summary>
public sealed class SprFile
{
	public string MaterialName { get; }
	public int TypeId { get; }
	public float WidthJku { get; }
	public float HeightJku { get; }
	public int GeometryMode { get; }
	public int LightMode { get; }
	public int TextureMode { get; }
	public float ExtraLight { get; }
	public Vector3 Offset { get; }
	public bool IsFullbright => LightMode == 0;

	private SprFile(
		string materialName,
		int typeId,
		float widthJku,
		float heightJku,
		int geometryMode,
		int lightMode,
		int textureMode,
		float extraLight,
		Vector3 offset )
	{
		MaterialName = materialName;
		TypeId = typeId;
		WidthJku = widthJku;
		HeightJku = heightJku;
		GeometryMode = geometryMode;
		LightMode = lightMode;
		TextureMode = textureMode;
		ExtraLight = extraLight;
		Offset = offset;
	}

	public static SprFile Parse( byte[] data, string sourceName = "" )
	{
		ArgumentNullException.ThrowIfNull( data );

		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );
		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var clean = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( clean.Length == 0 )
				continue;

			var tokens = clean.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 11 )
				throw new InvalidDataException( $"{(string.IsNullOrEmpty( sourceName ) ? "SPR" : sourceName)}: expected 11 fields, found {tokens.Length}." );

			string matName = tokens[0];
			int typeId = ParseInt( tokens[1] );
			float width = ParseFloat( tokens[2] );
			float height = ParseFloat( tokens[3] );
			int geoMode = ParseInt( tokens[4] );
			int lightMode = ParseInt( tokens[5] );
			int texMode = ParseInt( tokens[6] );
			float extraLight = ParseFloat( tokens[7] );
			var offset = new Vector3( ParseFloat( tokens[8] ), ParseFloat( tokens[9] ), ParseFloat( tokens[10] ) );

			if ( typeId is < 0 or > 2 || width <= 0f || height <= 0f )
				throw new InvalidDataException( $"{(string.IsNullOrEmpty( sourceName ) ? "SPR" : sourceName)}: invalid sprite parameters (type={typeId}, size={width}x{height})." );

			return new SprFile( matName, typeId, width, height, geoMode, lightMode, texMode, extraLight, offset );
		}

		throw new InvalidDataException( $"{(string.IsNullOrEmpty( sourceName ) ? "SPR" : sourceName)}: no sprite definition found." );
	}

	private static int ParseInt( string s ) => int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v ) ? v : 0;

	private static float ParseFloat( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v ) ? v : 0f;
}
