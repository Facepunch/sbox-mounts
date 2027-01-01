using System.Text;

namespace UnrealEngine5;

internal sealed class PhysicalMaterialData
{
	// UE class defaults apply to absent properties. An explicit zero has no payload.
	public float Friction = 0.7f;
	public float Restitution = 0.3f;
	public float Density = 1;
	public const float DefaultMassPower = 0.75f;
	public float RaiseMassToPower = DefaultMassPower;
	public byte SurfaceType;

	public PhysicalMaterialData( PackageData package )
	{
		var r = package.Open( package.Root );
		var fields = r.Properties();
		while ( fields.MoveNext( includeZeros: true ) )
		{
			switch ( fields.Current )
			{
				case 0: Friction = fields.IsZero ? 0 : r.Float(); break;
				case 4: Restitution = fields.IsZero ? 0 : r.Float(); break;
				case 7: Density = fields.IsZero ? 0 : r.Float(); break;
				case 11: RaiseMassToPower = fields.IsZero ? 0 : r.Float(); break;
				case 14: SurfaceType = fields.IsZero ? (byte)0 : r.Byte(); break;
				case > 14: return;
				default:
					if ( !fields.IsZero ) r.Take( fields.Current is 2 or 3 or 5 or 6 ? 1 : 4 );
					break;
			}
		}
	}

	// EPhysicalSurface numbers are defined by each project's DefaultEngine.ini.
	public static Dictionary<byte, string> ReadSurfaceTypes( byte[] config )
	{
		var types = new Dictionary<byte, string>();
		foreach ( var line in Encoding.UTF8.GetString( config ).AsSpan().EnumerateLines() )
		{
			var entry = line.Trim().TrimStart( '+' );
			if ( !entry.StartsWith( "PhysicalSurfaces=" ) ) continue;

			byte id = 0;
			string name = null;
			var values = entry["PhysicalSurfaces=".Length..].Trim().TrimStart( '(' ).TrimEnd( ')' );
			foreach ( var range in values.Split( ',' ) )
			{
				var value = values[range].Trim();
				if ( value.StartsWith( "Type=SurfaceType" ) ) byte.TryParse( value["Type=SurfaceType".Length..], out id );
				if ( value.StartsWith( "Name=" ) ) name = value["Name=".Length..].Trim( '"' ).ToString();
			}
			if ( id != 0 && !string.IsNullOrEmpty( name ) ) types[id] = name;
		}
		return types;
	}
}
