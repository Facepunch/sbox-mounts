using System;
using Source1.Portals;

namespace Source1.Valve;

public sealed partial class Portal
{
	// A floor-to-wall fling turns falling speed into horizontal speed in
	// one tick. Let weapon bob reach full strength over 0.2 seconds.
	protected internal override ViewModelMotion.Settings ViewModelMovement { get; } = new( BobAcceleration: 1600 );

	internal override bool UseMapEventQueue => true;
	internal override void ConfigureWorld( GameObject world )
	{
		world.AddComponent<ChamberPhysics>();
		world.AddComponent<ChamberRegeneration>();
		if ( !Application.IsHeadless ) world.AddComponent<SourceIrradiance>();
	}

	// Single-player Source chooses the first master start, falling back
	// to the first start in entity order. Some chambers have multiple masters.
	internal override MapEntity PreferredPlayerStart( BspFile bsp )
	{
		MapEntity first = null;
		foreach ( var entity in bsp.Entities )
		{
			if ( entity.Get( "classname" ) != "info_player_start" ) continue;
			if ( (entity.Integer( "spawnflags" ) & 1) != 0 ) return entity;
			first ??= entity;
		}
		return first;
	}

	// The original viewmodel includes an unused HL2 arm mesh with no
	// matching material in Portal. Skip it at every level of detail.
	internal override bool IncludeModelMesh( string path, MdlFile model, int material ) =>
		!path.Equals( "models/weapons/v_portalgun.mdl", StringComparison.OrdinalIgnoreCase )
			|| !string.Equals( model.GetMaterialName( model.GetSkinMaterial( material, 0 ) ), "v_hands.vmt", StringComparison.OrdinalIgnoreCase );

	internal override Action<BspFile, GameObject, IReadOnlySet<int>> ConfigureBrush => PortalSurfaceFlags.Build;

	internal override string KinematicPropModel( string className ) =>
		className == "prop_portal_stats_display" ? "models/props/round_elevator_body.mdl" : null;

	internal override Func<MapEntity, string> MapClassFilter( string className ) =>
		className == "filter_combineball_type"
			? static entity => entity.Integer( "balltype" ) == 3 ? "prop_energy_ball" : "prop_combine_ball"
			: base.MapClassFilter( className );

	internal override Func<MapEntity, GameObject, Component> MapPhysicsProp( string className ) =>
		className == "prop_glados_core" ? ChamberCore.Create : null;

	internal override void ConfigurePhysicsProp( GameObject instance, string model )
	{
		if ( model.Equals( "models/props/metal_box.mdl", StringComparison.OrdinalIgnoreCase ) ||
			model.Equals( "models/props/sphere.mdl", StringComparison.OrdinalIgnoreCase ) )
			instance.AddComponent<ChamberCarry>();
	}

	static GameObject CreatePoint( MapEntity entity, GameObject world ) => new GameObject( true, entity.Get( "targetname", entity.Get( "classname" ) ) )
	{
		Parent = world.Scene,
		NetworkMode = NetworkMode.Object,
		LocalPosition = entity.Vector( "origin" ),
		LocalRotation = Rotation.From( entity.Angles )
	};

	internal static PortalVolume CreateVolume( MapEntity entity, GameObject world, BspFile bsp )
	{
		var type = entity.Get( "classname" );
		PortalVolume.Kinds? kind = type switch
		{
			"trigger_portal_cleanser" => PortalVolume.Kinds.Cleanser,
			"func_noportal_volume" => PortalVolume.Kinds.NoPortal,
			"func_portal_detector" => PortalVolume.Kinds.Detector,
			"func_portal_orientation" => PortalVolume.Kinds.Orientation,
			"func_portal_bumper" => PortalVolume.Kinds.Bumper,
			_ => null
		};
		if ( kind is null ) return null;
		var path = entity.Get( "model" );
		if ( path?.StartsWith( '*' ) != true || !int.TryParse( path.AsSpan( 1 ), out var index ) || index <= 0 || index >= bsp.Models.Length )
			return null;

		if ( bsp.IsSkyboxEntity( entity, e => e.Angles ) ) return null;
		var brush = bsp.Models[index];
		var go = CreatePoint( entity, world );
		go.Tags.Add( "source1_entity" );
		go.Tags.Add( ActivatorFilter.ClassTag + type );
		var volume = go.AddComponent<PortalVolume>();
		volume.Kind = kind.Value;
		volume.Bounds = new BBox( brush.Mins, brush.Maxs );
		volume.Active = kind is PortalVolume.Kinds.Cleanser or PortalVolume.Kinds.Orientation
			? entity.Integer( "StartDisabled" ) == 0
			: (entity.Integer( "spawnflags" ) & 1) == 0;
		volume.LinkageGroup = entity.Integer( "LinkageGroupID" );
		volume.MatchLinkedAngles = entity.Integer( "MatchLinkedAngles" ) != 0;
		volume.AnglesToFace = entity.Vector( "AnglesToFace" );
		return volume;
	}

	internal override Component CreateMapPoint( MapEntity entity, GameObject world, BspFile bsp, string contentRoot )
	{
		var type = entity.Get( "classname" );
		switch ( type )
		{
			case "point_clientcommand":
				return CreatePoint( entity, world ).AddComponent<ChamberPlayerInput>();

			case "point_bonusmaps_accessor":
				var bonus = CreatePoint( entity, world ).AddComponent<BonusMapAccessor>();
				bonus.FileName = entity.Get( "filename" );
				bonus.MapName = entity.Get( "mapname" );
				return bonus;

			case "env_portal_credits":
				var credits = CreatePoint( entity, world ).AddComponent<PortalCredits>();
				credits.ReadStaff( this );
				return credits;

			case "vgui_neurotoxin_countdown":
				var display = CreatePoint( entity, world ).AddComponent<NeurotoxinCountdown>();
				display.Width = entity.Number( "width" );
				display.Height = entity.Number( "height" );
				return display;

			case "env_physexplosion":
				var blast = CreatePoint( entity, world ).AddComponent<MapPhysicsExplosion>();
				blast.Magnitude = entity.Number( "magnitude" );
				blast.Radius = entity.Number( "radius" );
				blast.InnerRadius = entity.Number( "inner_radius" );
				blast.SpawnFlags = (MapPhysicsExplosion.Options)entity.Integer( "spawnflags" );
				return blast;

			case "point_template":
			case "env_entity_maker":
				return CreatePoint( entity, world ).AddComponent<MapTemplate>();

			case "npc_rocket_turret":
				var emplacement = CreatePoint( entity, world );
				emplacement.Tags.Add( ActivatorFilter.ClassTag + type );
				var renderer = emplacement.AddComponent<SkinnedModelRenderer>();
				renderer.Model = Model.Load( $"mount://{Ident}/models/props_bts/rocket_sentry.mdl.vmdl" );
				renderer.CreateAttachments = true;
				emplacement.AddComponent<ModelCollider>().Model = renderer.Model;
				var rocket = emplacement.AddComponent<Source1.Portal.RocketSentry>();
				rocket.Renderer = renderer;
				rocket.StartInactive = (entity.Integer( "spawnflags" ) & 1) != 0;
				return rocket;

			case "npc_portal_turret_floor":
			case "npc_security_camera":
				var turret = type == "npc_portal_turret_floor";
				var device = CreatePoint( entity, world );
				device.Tags.Add( ActivatorFilter.ClassTag + type );
				var visual = device.AddComponent<SkinnedModelRenderer>();
				var model = turret ? "turret_01" : "security_camera";
				visual.Model = Model.Load( $"mount://{Ident}/models/props/{model}.mdl.vmdl" );
				visual.CreateAttachments = true;
				device.AddComponent<ModelCollider>().Model = visual.Model;
				var body = device.AddComponent<Rigidbody>();
				body.MotionEnabled = turret;
				body.StartAsleep = true;
				if ( !turret ) return device.AddComponent<SecurityCamera>();
				device.AddComponent<ChamberCarry>();
				var sentry = device.AddComponent<Source1.Portal.Sentry>();
				sentry.Renderer = visual;
				var turretFlags = entity.Integer( "spawnflags" );
				sentry.StartInactive = (turretFlags & 64) != 0;
				sentry.FastRetire = (turretFlags & 128) != 0;
				sentry.OutOfAmmo = (turretFlags & 256) != 0;
				sentry.ApplyBulletForce = entity.Integer( "DamageForce", 1 ) != 0;
				return sentry;

			case "logic_choreographed_scene":
				var scene = CreatePoint( entity, world ).AddComponent<ChamberScene>();
				scene.SceneFile = entity.Get( "SceneFile" );
				return scene;

			case "info_particle_system":
				var particles = CreatePoint( entity, world ).AddComponent<ChamberParticles>();
				particles.Effect = entity.Get( "effect_name" );
				particles.Running = entity.Integer( "start_active" ) != 0;
				return particles;

			case "ambient_generic":
				var sound = CreatePoint( entity, world ).AddComponent<ChamberSound>();
				sound.Cue = entity.Get( "message" );
				sound.SourceName = entity.Get( "SourceEntityName" );
				var flags = entity.Integer( "spawnflags" );
				sound.StartPlaying = (flags & 48) == 0;
				sound.Everywhere = (flags & 1) != 0;
				sound.Volume = entity.Number( "health", 10 ) * 0.1f;
				sound.Pitch = entity.Number( "pitch", 100 ) * 0.01f;
				return sound;

			case "prop_portal":
				var portal = CreatePoint( entity, world ).AddComponent<MapPortal>();
				portal.LinkageGroup = entity.Integer( "LinkageGroupID" );
				portal.Orange = entity.Integer( "PortalTwo" ) != 0;
				portal.Open = entity.Integer( "Activated" ) != 0;
				return portal;

			case "weapon_portalgun":
				var point = CreatePoint( entity, world );
				var trigger = point.AddComponent<SphereCollider>();
				trigger.IsTrigger = true;
				trigger.Radius = 16;
				point.AddComponent<SkinnedModelRenderer>().Model = Model.Load( $"mount://{Ident}/models/weapons/w_portalgun.mdl.vmdl" );
				var pickup = point.AddComponent<PortalGunPickup>();
				pickup.Prefab = $"mount://{Ident}/entities/weapons/portalgun.prefab";
				pickup.Gun = point.AddComponent<PortalGun>();
				pickup.Gun.CanFireBlue = entity.Integer( "CanFirePortal1" ) != 0;
				pickup.Gun.CanFireOrange = entity.Integer( "CanFirePortal2" ) != 0;
				return pickup;

			case "point_energy_ball_launcher":
				var launcher = CreatePoint( entity, world ).AddComponent<EnergyBallLauncher>();
				launcher.Speed = entity.Number( "maxspeed" );
				launcher.Radius = entity.Number( "ballradius" );
				launcher.Lifetime = entity.Number( "BallLifetime" );
				launcher.MinLifeAfterPortal = entity.Number( "MinLifeAfterPortal" );
				launcher.RespawnTime = entity.Number( "ballrespawntime" );
				launcher.Automatic = entity.Integer( "ballcount" ) > 0;
				launcher.Disabled = (entity.Integer( "spawnflags" ) & 4096) != 0;
				return launcher;
		}
		return CreateVolume( entity, world, bsp );
	}
}
