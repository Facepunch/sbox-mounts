using System;

namespace Source1.Vtmb;

partial class MapLoader
{
	private static void AddManholeTravel( BspFile bsp, MapEntity entity, GameObject instance, BBox bounds )
	{
		foreach ( var (key, value) in entity.KeyValues )
		{
			if ( !key.Equals( "OnActivate", StringComparison.OrdinalIgnoreCase ) )
				continue;
			var fields = value.Split( value.Contains( '\x1b' ) ? '\x1b' : ',', 3 );
			if ( fields.Length < 2 || !fields[1].Equals( "Teleport", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var destination = bsp.Entities.FirstOrDefault( target =>
				target.ClassName.Equals( "point_teleport", StringComparison.OrdinalIgnoreCase )
				&& string.Equals( target.Get( "targetname" ), fields[0], StringComparison.OrdinalIgnoreCase )
				&& string.Equals( target.Get( "target" ), "!player", StringComparison.OrdinalIgnoreCase ) );
			if ( destination is null ) continue;

			var use = instance.AddComponent<ManholeTravel>();
			use.Destination = new Transform( destination.Vector( "origin" ), Rotation.From( destination.Angles ) );
			var collider = instance.AddComponent<BoxCollider>();
			collider.IsTrigger = true;
			collider.Static = true;
			collider.Center = bounds.Center;
			// The thin cover needs a use target that reaches above and below the surrounding floor.
			var size = bounds.Size;
			collider.Scale = new Vector3( MathF.Max( size.x, 8 ), MathF.Max( size.y, 8 ), MathF.Max( size.z, 8 ) );
			use.UseCollider = collider;
			return;
		}
	}
}
