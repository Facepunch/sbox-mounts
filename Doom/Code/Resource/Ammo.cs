namespace Doom;

internal sealed class AmmoLoader( string title, int capacity ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = capacity };
}

internal sealed record AmmoPool( string Name, string Title, int Capacity, int Clip, string Directory = "ammo" )
{
	internal string Path => $"{Directory}/{Name}.ammo";
}

internal enum AmmoSlot { Bullets, Shells, Cells, Rockets }

internal static class AmmoPools
{
	internal static readonly AmmoPool[] Defaults =
		[new( "bullets", "Bullets", 200, 10 ), new( "shells", "Shells", 50, 4 ), new( "cells", "Cells", 300, 20 ), new( "rockets", "Rockets", 50, 1 )];

	internal static void Register( MountContext context, IEnumerable<AmmoPool> pools )
	{
		foreach ( var pool in pools )
			context.Add( ResourceType.GameResource, pool.Path, new AmmoLoader( pool.Title, pool.Capacity ) );
	}

	// Map copies can use different resource paths for the same authored ammo settings.
	internal static string PickupVariant( int id, AmmoPool[] pools )
	{
		if ( id == 8 )
		{
			var changes = pools.Where( p => p.Directory != "ammo" ).Select( p => $"{p.Title} +{p.Clip}/{p.Capacity}" );
			var label = string.Join( ", ", changes );
			return label.Length == 0 ? null : $"Backpack ({label})";
		}

		if ( Pickup( id, pools ) is not { } pickup || pickup.Pool.Directory == "ammo" ) return null;
		var (pool, clips) = pickup;
		return $"{pool.Title} (+{(long)clips * pool.Clip}/{pool.Capacity})";
	}

	internal static (AmmoPool Pool, int Clips)? Pickup( int thing, AmmoPool[] pools ) => thing switch
	{
		2007 => (pools[(int)AmmoSlot.Bullets], 1), 2048 => (pools[(int)AmmoSlot.Bullets], 5),
		2008 => (pools[(int)AmmoSlot.Shells], 1), 2049 => (pools[(int)AmmoSlot.Shells], 5),
		2047 => (pools[(int)AmmoSlot.Cells], 1), 17 => (pools[(int)AmmoSlot.Cells], 5),
		2010 => (pools[(int)AmmoSlot.Rockets], 1), 2046 => (pools[(int)AmmoSlot.Rockets], 5),
		_ => null
	};
}
