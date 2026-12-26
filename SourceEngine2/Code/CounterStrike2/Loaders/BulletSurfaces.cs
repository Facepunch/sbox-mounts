using Sandbox;
using Sandbox.Mounting;
using SourceEngine2.Base;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace SourceEngine2.CounterStrike2;

sealed class BulletSurfaces : GameResource
{
	internal const string File = "scripts/surfaceproperties_game.vdata";

	internal sealed class Loader( Content content ) : ResourceLoader
	{
		protected override object Load()
		{
			if ( content.Read( "scripts/surfaceproperties_game.txt" ) is not { } bytes ) return null;
			var table = new BulletSurfaces();
			foreach ( var row in GameMount.SurfaceRows( bytes ) )
			{
				var hasModifier = float.TryParse( row.GetValueOrDefault( "bulletPenetrationDistanceModifier" ), CultureInfo.InvariantCulture, out var modifier );
				table.entries[row["surfacePropertyName"]] = new( row.GetValueOrDefault( "gamematerial" ), hasModifier ? modifier : null );
			}
			return table.entries.ContainsKey( "default" ) ? table : null;
		}
	}

	internal readonly record struct Material( string Kind, float Modifier );
	readonly Dictionary<Surface, Material> resolved = new();
	readonly Dictionary<string, (string Kind, float? Modifier)> entries = new( StringComparer.OrdinalIgnoreCase );

	internal Material Resolve( Surface surface )
	{
		var fallback = entries["default"];
		var basis = new Material( fallback.Kind, fallback.Modifier ?? 0 );
		if ( surface?.ResourceName is not { } name ) return basis;
		if ( resolved.TryGetValue( surface, out var result ) ) return result;

		// Wood planks inherit the material code but override the distance modifier.
		// An explicit zero (plastic_solid) blocks the bullet instead of inheriting.
		var (kind, modifier) = entries.GetValueOrDefault( name );
		if ( (kind is null || modifier is null) && !string.IsNullOrEmpty( surface.BaseSurface ) )
		{
			resolved[surface] = basis;
			basis = Resolve( surface.GetBaseSurface() );
		}
		return resolved[surface] = new( kind ?? basis.Kind, modifier ?? basis.Modifier );
	}
}
