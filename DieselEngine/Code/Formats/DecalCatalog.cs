using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;

namespace Diesel;

sealed class DecalCatalog
{
	internal sealed record Entry( string Name, string Color, string Normal, Vector3 MinSize, Vector3 MaxSize,
		float Sustain, float Release, float MinRotation, float MaxRotation, Vector4[] Rects, string Opacity = null );
	internal sealed record Response( string Material, string Event, string Decal, string Effect );
	public string SourceXml { get; }
	public Dictionary<string, Entry> Entries { get; } = [];
	public List<Response> Responses { get; } = [];

	public DecalCatalog( byte[] bytes )
	{
		SourceXml = Encoding.UTF8.GetString( bytes ).TrimEnd( '\0' );
		// The shipped glass_unbreakable closing tag omits its final >.
		var text = Regex.Replace( SourceXml, @"</decal_type(?=\s*<)", "</decal_type>" );
		var root = XmlNode.Parse( text );
		foreach ( var node in root.Elements( "decal_type" ) )
		{
			var name = node.Attribute( "name" );
			if ( name is "blank" or "none" ) continue;
			var min = EffectDefinition.Vector( node, "size_min", EffectDefinition.Vector( node, "size", new Vector3( 20 ) ) );
			var max = EffectDefinition.Vector( node, "size_max", min );
			if ( min.x <= 0 || min.y <= 0 || min.z <= 0 || max.x < min.x || max.y < min.y || max.z < min.z )
				throw new InvalidDataException( $"Invalid decal dimensions: {name}" );
			var rects = node.Elements( "variation" ).Select( v =>
			{
				var values = v.Attribute( "uv_rect" ).Split( (char[])null, StringSplitOptions.RemoveEmptyEntries )
					.Select( s => float.Parse( s, CultureInfo.InvariantCulture ) ).ToArray();
				if ( values.Length != 4 || values.Any( v => !float.IsFinite( v ) ) || values[0] < 0 || values[1] < 0
					|| values[2] <= 0 || values[3] <= 0 || values[0] + values[2] > 1 || values[1] + values[3] > 1 )
					throw new InvalidDataException( $"Invalid decal atlas rectangle: {name}" );
				return new Vector4( values[0], values[1], values[2], values[3] );
			} ).ToArray();
			Entries.Add( name, new( name, node.Attribute( "diffuse_texture" ), node.Attribute( "bump_normal_texture" ),
				min * Coordinates.Scale, max * Coordinates.Scale, EffectDefinition.Number( node, "sustain", 20 ),
				EffectDefinition.Number( node, "release", 2 ), EffectDefinition.Number( node, "rotate_min" ),
				EffectDefinition.Number( node, "rotate_max" ), rects.Length > 0 ? rects : [new Vector4( 0, 0, 1, 1 )] ) );
		}
		foreach ( var material in root.Elements( "material" ) )
			foreach ( var effect in material.Elements( "effect" ) )
				Responses.Add( new( material.Attribute( "name" ), effect.Attribute( "name" ),
					effect.Attribute( "decal_type" ), effect.Attribute( "redirect" ) ) );
	}
}
