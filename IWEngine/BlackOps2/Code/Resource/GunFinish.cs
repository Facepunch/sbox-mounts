using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>What an upgraded gun looks like: which of its materials change, and into what.</summary>
sealed class GunFinish
{
	/// <summary>The game's own numbers for what comes out of the Pack-a-Punch, for most maps, for Mob of the Dead and for Origins.</summary>
	const int Standard = 3, Lava = 8, Crystal = 12;

	/// <param name="To">The finish.</param>
	/// <param name="TileX">How often it repeats across the gun.</param>
	/// <param name="OwnGloss">How much of the gun's own gloss stays, from 0 to 1.</param>
	/// <param name="Bumps">How strong the finish's relief is.</param>
	/// <param name="OwnBumps">Whether the gun's own relief shows too.</param>
	public sealed record Look( ZoneMaterial To, float TileX, float TileY, float OwnGloss, float Bumps, bool OwnBumps );

	/// <summary>The game tells by a relief from this up that the gun's own shows too.</summary>
	const float WithOwnBumps = 10;

	readonly Dictionary<string, Look> _looks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The finish that a gun gets on the map it's from. Null when the game has none for it.</summary>
	public static GunFinish Find( ZoneCamo camo, string zone )
	{
		if ( camo is null ) return null;
		int[] wanted = zone.Contains( "tomb" ) ? [Crystal, Standard, Lava] : zone.Contains( "prison" ) ? [Lava, Standard, Crystal] : [Standard, Lava, Crystal];
		foreach ( int number in wanted.Where( x => x < camo.Materials.Length ) )
		{
			var finish = new GunFinish();
			foreach ( var part in camo.Materials[number] )
				for ( int i = 0; i < Math.Min( part.From.Length, part.To.Length ); i++ )
					if ( part.From[i] is { } from && part.To[i] is { } to )
						finish._looks[NameOf( from )] = new( to, part.Numbers[0], part.Numbers[1], part.Numbers[2], part.Numbers[3] % WithOwnBumps, part.Numbers[3] >= WithOwnBumps );
			if ( finish._looks.Count > 0 ) return finish;
		}
		return null;
	}

	static string NameOf( ZoneMaterial material ) => material.Name.TrimStart( ',' );

	/// <summary>What becomes of a material, or null when it stays as it is.</summary>
	public Look For( ZoneMaterial material ) => material is null ? null : _looks.GetValueOrDefault( NameOf( material ) );
}
