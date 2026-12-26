using Source1.Portals;

namespace Source1.Valve;

public sealed partial class Portal
{
	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		var type = entity.Get( "classname" );
		GameObject CreatePoint() => new GameObject( true, entity.Get( "targetname", type ) )
		{
			Parent = world.Scene,
			NetworkMode = NetworkMode.Object,
			LocalPosition = entity.Vector( "origin" ),
			LocalRotation = Rotation.From( entity.Angles )
		};

		switch ( type )
		{
			case "prop_portal":
				var portal = CreatePoint().AddComponent<MapPortal>();
				portal.MountName = Ident;
				portal.Orange = entity.Integer( "PortalTwo" ) != 0;
				portal.Open = entity.Integer( "Activated" ) != 0;
				return portal;

			case "weapon_portalgun":
				var point = CreatePoint();
				var trigger = point.AddComponent<SphereCollider>();
				trigger.IsTrigger = true;
				trigger.Radius = 16;
				point.AddComponent<ModelRenderer>().Model = Model.Load( $"mount://{Ident}/models/weapons/w_portalgun.mdl.vmdl" );
				var pickup = point.AddComponent<PortalGunPickup>();
				pickup.Prefab = $"mount://{Ident}/entities/weapons/portalgun.prefab";
				pickup.Blue = entity.Integer( "CanFirePortal1" ) != 0;
				pickup.Orange = entity.Integer( "CanFirePortal2" ) != 0;
				return pickup;

			case "point_energy_ball_launcher":
				var launcher = CreatePoint().AddComponent<EnergyBallLauncher>();
				launcher.MountName = Ident;
				launcher.Speed = entity.Number( "maxspeed" );
				launcher.Radius = entity.Number( "ballradius" );
				launcher.Lifetime = entity.Number( "BallLifetime" );
				launcher.MinLifeAfterPortal = entity.Number( "MinLifeAfterPortal" );
				launcher.RespawnTime = entity.Number( "ballrespawntime" );
				launcher.Automatic = entity.Integer( "ballcount" ) > 0;
				launcher.Disabled = (entity.Integer( "spawnflags" ) & 4096) != 0;
				return launcher;
		}
		return null;
	}
}
