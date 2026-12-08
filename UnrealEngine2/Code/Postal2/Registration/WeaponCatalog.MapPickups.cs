using System;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed partial class WeaponCatalog
{
	readonly Dictionary<string, string> itemPaths = new( StringComparer.OrdinalIgnoreCase );

	internal string DayBlockerMesh => Inherited( "Postal2Game/DayBlocker", e => e.Model );

	internal Dictionary<string, (string Mesh, float Scale)> MapPhysicsClasses()
	{
		var props = new Dictionary<string, (string, float)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var key in classes.Keys )
			if ( DerivesFrom( key, "Engine/KActor" ) )
				props[key] = (Inherited( key, e => e.Model ), Inherited( key, e => e.Scale ) ?? 1);
		return props;
	}

	internal Dictionary<string, (string Path, float Scale)> MapPickups( GameMount host )
	{
		var pickups = new Dictionary<string, (string, float)>( StringComparer.OrdinalIgnoreCase );
		foreach ( var (key, entry) in classes )
		{
			if ( !entry.DefaultsLoaded || !DerivesFrom( key, "Postal2Game/P2WeaponPickup" ) ) continue;
			if ( Inherited( key, e => e.Inventory ) is not { } weapon ) continue;
			var id = firearms.TryGetValue( weapon, out var firearm ) ? firearm.Id : weapon;
			var path = $"mount://{host.Ident}/entities/weapons/{id}.prefab";
			if ( host.GetByPath( path ) is not null ) pickups[key] = (path, Inherited( key, e => e.Scale ) ?? 1);
		}
		foreach ( var (key, path) in itemPaths )
			pickups[key] = ($"mount://{host.Ident}/{path}", Inherited( key, e => e.Scale ) ?? 1);
		return pickups;
	}
}
