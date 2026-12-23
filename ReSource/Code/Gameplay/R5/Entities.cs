using System;

namespace Respawn.R5;

/// <summary>
/// Iconic Apex Legends vehicles and interactive entities: drivable Olympus Trident hovercraft, Octane Jump Pad,
/// Supply Bin, Care Package, Caustic Nox Gas Trap, Lifeline D.O.C. Heal Drone, Death Box, Rampart Amped Cover,
/// Crafting Replicator, and Apex Nessie!
/// </summary>
[Library]
public static class ApexEntities
{
	private static Rigidbody MakeGrabbable( GameObject root, float mass, bool floating = false )
	{
		root.Tags.Add( "enable_on_physcannon" );
		var rb = root.Components.GetOrCreate<Rigidbody>();
		rb.MotionEnabled = true;
		rb.MassOverride = Math.Clamp( mass, 5f, 220f );
		if ( floating )
		{
			rb.Gravity = false;
			rb.LinearDamping = 6f;
			rb.AngularDamping = 6f;
		}
		return rb;
	}

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> All()
	{
		// 1. Drivable Trident Hovercraft (Vehicle!)
		yield return new( "r5", EntityKind.Building, "r5_trident", "Trident Hovercraft",
			"mdl/vehicle/olympus_hovercraft/olympus_hovercraft_trident.rmdl", null )
		{
			FallbackModel = "mdl/vehicle/olympus_hovercraft/olympus_hovercraft_v2.rmdl",
			Description = "Drivable Olympus Hovercraft (E to drive, Shift/LMB Boost, Space Jump, Ctrl Drift)",
			Build = p =>
			{
				p.Root.NetworkMode = NetworkMode.Object;
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 32f );
				col.Scale = new Vector3( 196f, 122f, 54f );
				MakeGrabbable( p.Root, 180f, floating: true );
				p.Root.AddComponent<ApexTridentVehicle>();
			}
		};

		// 2. Octane Jump Pad
		yield return new( "r5", EntityKind.Building, "r5_jump_pad", "Octane Jump Pad",
			"mdl/props/octane_jump_pad/octane_jump_pad.rmdl", null )
		{
			Description = "Launches players and props high into the air",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 6 );
				col.Scale = new Vector3( 46, 46, 12 );
				MakeGrabbable( p.Root, 35f );
				p.Root.AddComponent<ApexJumpPad>();
			}
		};

		// 3. Supply Bin
		yield return new( "r5", EntityKind.Pickup, "r5_loot_bin", "Supply Bin",
			"mdl/props/loot_bin/loot_bin_01_animated.rmdl", null )
		{
			Description = "Press E to open and spawn random Apex weapons",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 22 );
				col.Scale = new Vector3( 96, 48, 44 );
				MakeGrabbable( p.Root, 85f );
				var bin = p.Root.AddComponent<ApexLootContainer>();
				bin.IsCarePackage = false;
			}
		};

		// 4. Care Package
		yield return new( "r5", EntityKind.Pickup, "r5_care_package", "Care Package",
			"mdl/vehicle/droppod_loot/droppod_loot_animated.rmdl", null )
		{
			Description = "Press E to open and drop mythic Care Package weapons",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 48 );
				col.Scale = new Vector3( 64, 64, 96 );
				MakeGrabbable( p.Root, 120f );
				var bin = p.Root.AddComponent<ApexLootContainer>();
				bin.IsCarePackage = true;
			}
		};

		// 5. Caustic Nox Gas Trap
		yield return new( "r5", EntityKind.Building, "r5_caustic_trap", "Caustic Nox Gas Trap",
			"mdl/props/caustic_gas_tank/caustic_gas_tank.rmdl", null )
		{
			Description = "Detonates into a toxic Nox gas cloud when enemies approach or shoot it",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 18 );
				col.Scale = new Vector3( 26, 26, 36 );
				MakeGrabbable( p.Root, 25f );
				p.Root.AddComponent<ApexCausticTrap>();
			}
		};

		// 6. Lifeline D.O.C. Heal Drone
		yield return new( "r5", EntityKind.Charger, "r5_lifeline_drone", "Lifeline D.O.C. Heal Drone",
			"mdl/props/lifeline_drone/lifeline_drone.rmdl", null )
		{
			Description = "Hovers and heals nearby players continuously",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<SphereCollider>();
				col.Center = new Vector3( 0, 0, 32 );
				col.Radius = 18f;
				MakeGrabbable( p.Root, 20f, floating: true );
				p.Root.AddComponent<ApexHealDrone>();
			}
		};

		// 7. Death Box (Ammo & Health Refill)
		yield return new( "r5", EntityKind.Pickup, "r5_death_box", "Death Box",
			"mdl/props/death_box/death_box_01.rmdl", null )
		{
			Description = "Press E to refill health and weapon ammunition",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 12 );
				col.Scale = new Vector3( 36, 24, 24 );
				MakeGrabbable( p.Root, 35f );
				p.Root.AddComponent<ApexDeathBox>();
			}
		};

		// 8. Rampart Amped Cover
		yield return new( "r5", EntityKind.Building, "r5_amped_cover", "Rampart Amped Cover",
			"mdl/props/rampart_cover_wall/rampart_cover_wall.rmdl", null )
		{
			Description = "Deployable ballistic cover with one-way +20% amped energy barrier (blocks enemy shots, amps outgoing fire)",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 22 );
				col.Scale = new Vector3( 16, 108, 44 );
				MakeGrabbable( p.Root, 65f );
				p.Root.AddComponent<ApexAmpedCover>();
			}
		};

		// 8b. Rampart Mounted Sheila Emplacement
		yield return new( "r5", EntityKind.Building, "r5_mounted_sheila", "Sheila Emplacement",
			"mdl/props/rampart_turret/rampart_turret.rmdl", null )
		{
			Description = "Mountable Rampart Sheila turret (E to mount, Crouch+E to pack up; also press T with Mobile Sheila to mount onto any surface or Trident!)",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 28 );
				col.Scale = new Vector3( 44, 38, 56 );
				MakeGrabbable( p.Root, 75f );
				p.Root.AddComponent<ApexMountedTurret>();
			}
		};

		// 9. Crafting Replicator
		yield return new( "r5", EntityKind.Charger, "r5_replicator", "Crafting Replicator",
			"mdl/props/crafting_replicator/crafting_replicator.rmdl", null )
		{
			Description = "Press E to craft a random Apex weapon",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0, 0, 44 );
				col.Scale = new Vector3( 60, 60, 88 );
				MakeGrabbable( p.Root, 110f );
				p.Root.AddComponent<ApexReplicator>();
			}
		};

		// 10. Apex Nessie
		yield return new( "r5", EntityKind.Pickup, "r5_nessie", "Apex Nessie",
			"mdl/props/nessie/nessie.rmdl", null )
		{
			Description = "Collectible Nessie plushie (Press E to squeak!)",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<SphereCollider>();
				col.Center = new Vector3( 0, 0, 8 );
				col.Radius = 9f;
				MakeGrabbable( p.Root, 8f );
				p.Root.AddComponent<ApexNessie>();
			}
		};

		// 11. Working Apex Single Door
		yield return new( "r5", EntityKind.Building, "r5_door_single", "Single Door",
			"mdl/door/canyonlands_door_single_02.rmdl", null )
		{
			Description = "Interactive breakable Apex door (Press E to open/close away from you, kick/shoot to breach)",
			Build = p =>
			{
				p.AddModel( p.Root );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 28f, 52f );
				col.Scale = new Vector3( 10f, 64f, 104f );
				MakeGrabbable( p.Root, 55f, floating: true );
				var door = p.Root.AddComponent<ApexDoor>();
				door.Style = ApexDoorStyle.Hinged;
				door.OpenAngle = 95f;
				door.Health = 100f;
			}
		};

		// 12. Working Apex Double Door (Linked Left + Right Leaves)
		yield return new( "r5", EntityKind.Building, "r5_door_double", "Double Door",
			"mdl/door/canyonlands_door_single_02.rmdl", null )
		{
			Description = "Paired breakable Apex double doors (Press E on either leaf to open both away from you)",
			Build = p =>
			{
				MakeGrabbable( p.Root, 90f, floating: true );

				var left = new GameObject( p.Root, true, "door_leaf_left" );
				left.LocalPosition = new Vector3( 0f, -60f, 0f );
				var lr = left.AddComponent<SkinnedModelRenderer>();
				lr.UseAnimGraph = false;
				var lm = left.AddComponent<MountedModel>();
				lm.MountName = "r5";
				lm.ModelPath = "mdl/door/canyonlands_door_single_02.rmdl";
				lm.Renderer = lr;
				var lcol = left.AddComponent<BoxCollider>();
				lcol.Center = new Vector3( 0f, 28f, 52f );
				lcol.Scale = new Vector3( 10f, 64f, 104f );
				var ldoor = left.AddComponent<ApexDoor>();
				ldoor.Style = ApexDoorStyle.Hinged;
				ldoor.OpenAngle = 95f;
				ldoor.Health = 100f;

				var right = new GameObject( p.Root, true, "door_leaf_right" );
				right.LocalPosition = new Vector3( 0f, 60f, 0f );
				right.LocalRotation = Rotation.FromYaw( 180f );
				var rr = right.AddComponent<SkinnedModelRenderer>();
				rr.UseAnimGraph = false;
				var rm = right.AddComponent<MountedModel>();
				rm.MountName = "r5";
				rm.ModelPath = "mdl/door/canyonlands_door_single_02.rmdl";
				rm.Renderer = rr;
				var rcol = right.AddComponent<BoxCollider>();
				rcol.Center = new Vector3( 0f, 28f, 52f );
				rcol.Scale = new Vector3( 10f, 64f, 104f );
				var rdoor = right.AddComponent<ApexDoor>();
				rdoor.Style = ApexDoorStyle.Hinged;
				rdoor.OpenAngle = 95f;
				rdoor.Health = 100f;
			}
		};

		// 13. Working Heavy Metal Swinging Door
		yield return new( "r5", EntityKind.Building, "r5_door_metal", "Metal Swinging Door",
			"mdl/door/metal_swinging_door_01.rmdl", null )
		{
			Description = "Heavy swinging Apex metal door (Press E to open/close)",
			Build = p =>
			{
				p.AddModel( p.Root );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( -31.5f, -10.7f, 52f );
				col.Scale = new Vector3( 65f, 16f, 104f );
				MakeGrabbable( p.Root, 75f, floating: true );
				var door = p.Root.AddComponent<ApexDoor>();
				door.Style = ApexDoorStyle.Hinged;
				door.OpenAngle = 95f;
				door.Health = 150f;
			}
		};

		// 14. Working Split Blast Door (Real Apex 256x256 Elevator / Bunker Blast Door — Slides Apart Left/Right!)
		yield return new( "r5", EntityKind.Building, "r5_door_blast", "Split Blast Door",
			"mdl/door/door_256x256x8_elevatorstyle02_animated.rmdl", null )
		{
			FallbackModel = "mdl/door/door_canyonlands_large_01_animated.rmdl",
			Description = "Heavy Apex 256x256 split blast door (Press E to slide the left and right leaves apart!)",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 128f );
				col.Scale = new Vector3( 16f, 256f, 256f );
				MakeGrabbable( p.Root, 140f, floating: true );
				var door = p.Root.AddComponent<ApexDoor>();
				door.Style = ApexDoorStyle.SplitHorizontal;
				door.IsSliding = true;
				door.IsHeavyDoor = true;
				door.SlideDistance = 116f;
			}
		};

		// 15b. Working Vertical Bunker Door (Real Apex Kings Canyon Large Vertical Sliding Door!)
		yield return new( "r5", EntityKind.Building, "r5_door_vertical", "Vertical Bunker Door",
			"mdl/door/door_canyonlands_large_01_animated.rmdl", null )
		{
			Description = "Heavy Apex Kings Canyon vertical sliding bunker door (Press E to raise/lower)",
			Build = p =>
			{
				p.AddModel( p.Root );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 19f, 0f, 96f );
				col.Scale = new Vector3( 30f, 184f, 192f );
				MakeGrabbable( p.Root, 125f, floating: true );
				var door = p.Root.AddComponent<ApexDoor>();
				door.Style = ApexDoorStyle.SlideVertical;
				door.IsSliding = true;
				door.IsHeavyDoor = true;
				door.SlideDistance = 168f;
			}
		};

		// 16. Working Storm Point Gravity Cannon
		yield return new( "r5", EntityKind.Building, "r5_gravity_cannon", "Gravity Cannon",
			"mdl/props/gravity_canon/tropics_gravity_cannon_01.rmdl", null )
		{
			FallbackModel = "mdl/props/gravity_cannon/gravity_cannon_v21_base_w.rmdl",
			Description = "Storm Point Gravity Cannon — step in to charge & launch players or Tridents across the map (auto-pairs with a cannon ahead!)",
			Build = p =>
			{
				var visual = new GameObject( p.Root, true, "gravity_cannon_mesh" );
				visual.LocalPosition = new Vector3( 488f, 0f, 82f );
				var r = visual.AddComponent<SkinnedModelRenderer>();
				r.UseAnimGraph = false;
				var m = visual.AddComponent<MountedModel>();
				m.MountName = "r5";
				m.ModelPath = "mdl/props/gravity_canon/tropics_gravity_cannon_01.rmdl";
				m.FallbackModelPath = "mdl/props/gravity_cannon/gravity_cannon_v21_base_w.rmdl";
				m.Renderer = r;
				m.Collider = visual.AddComponent<ModelCollider>();

				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 6f );
				col.Scale = new Vector3( 240f, 200f, 12f );
				MakeGrabbable( p.Root, 180f );

				var gc = p.Root.AddComponent<ApexGravityCannon>();
				gc.TriggerRadius = 135f;
				gc.ChargeDelay = 1.0f;
				gc.DefaultLaunchRange = 2200f;
			}
		};

		// 17. Working Mini Gravity Launcher
		yield return new( "r5", EntityKind.Building, "r5_gravity_launcher", "Gravity Launcher",
			"mdl/tropics/gravity_launcher_mini_01.rmdl", null )
		{
			Description = "Compact vertical Gravity Launcher pad (launches players & Tridents high with double-jump)",
			Build = p =>
			{
				p.AddModel( p.Root );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 6.5f );
				col.Scale = new Vector3( 96f, 96f, 13f );
				MakeGrabbable( p.Root, 45f );
				var launcher = p.Root.AddComponent<ApexSkydiveLauncher>();
				launcher.LaunchDirection = new Vector3( 0.25f, 0f, 1f ).Normal;
				launcher.UseLocalDirection = true;
				launcher.LaunchVelocity = 1120f;
				launcher.TriggerRadius = 60f;
				launcher.GrantDoubleJump = true;
			}
		};

		// 18. Working Horizontal Gravity Launcher
		yield return new( "r5", EntityKind.Building, "r5_horizontal_launcher", "Horizontal Gravity Launcher",
			"mdl/props/district_horizontal_launcher/district_horizontal_launcher_base_w.rmdl", null )
		{
			Description = "E-District Horizontal Gravity Launcher — rotates with Physgun to fire players & Tridents forward!",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				p.Model.Collider = p.Root.AddComponent<ModelCollider>();
				var baseCol = p.Root.AddComponent<BoxCollider>();
				baseCol.Center = new Vector3( 41f, 0f, 3f );
				baseCol.Scale = new Vector3( 196f, 132f, 6f );
				MakeGrabbable( p.Root, 95f );
				var launcher = p.Root.AddComponent<ApexSkydiveLauncher>();
				launcher.LaunchDirection = new Vector3( 1f, 0f, 0.50f ).Normal;
				launcher.UseLocalDirection = true;
				launcher.LaunchVelocity = 1380f;
				launcher.TriggerBoxMins = new Vector3( -58f, -58f, 4f );
				launcher.TriggerBoxMaxs = new Vector3( 138f, 58f, 128f );
				launcher.GrantDoubleJump = true;
			}
		};

		// 19. Working Gravity Lift (Persistent Horizon Space Elevator)
		yield return new( "r5", EntityKind.Building, "r5_gravity_lift", "Gravity Lift",
			"mdl/props/nova_trophy_system/nova_trophy_system.rmdl", null )
		{
			Description = "Swirling vertical Gravity Lift column that launches players and props smoothly into the air",
			Build = p =>
			{
				p.AddModel( p.Root, bones: true );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 8f );
				col.Scale = new Vector3( 36f, 36f, 16f );
				MakeGrabbable( p.Root, 25f );
				var lift = p.Root.AddComponent<ApexGravityLift>();
				lift.Persistent = true;
				lift.LiftHeight = 460f;
				lift.LiftRadius = 74f;
			}
		};

		// 20. Working Jump Tower / Evac Balloon
		yield return new( "r5", EntityKind.Building, "r5_jump_tower", "Jump Tower",
			"mdl/props/evac_tower_weight/evac_tower_weight.rmdl", null )
		{
			Description = "Deployable Redeploy Balloon / Jump Tower — press E at the base to zip up and skydive across the map!",
			Build = p =>
			{
				p.AddModel( p.Root );
				var col = p.Root.AddComponent<BoxCollider>();
				col.Center = new Vector3( 0f, 0f, 31f );
				col.Scale = new Vector3( 30f, 30f, 62f );
				MakeGrabbable( p.Root, 75f, floating: true );
				p.Root.AddComponent<ApexJumpTower>();
			}
		};
	}
}

/// <summary>
/// Authentic Apex Legends Octane Jump Pad (<c>sh_jump_pads.gnut</c>):
/// - Standing/running launch: high arc (740 horiz / 640 up)
/// - Crouching/sliding launch: low flat long-distance arc (980 horiz / 415 up)
/// - Stationary/vertical launch: straight up boost (760 up)
/// - Guaranteed midair directional double-jump redirect (even with custom movement disabled!)
/// - Launches Trident Hovercrafts (<c>P_launchpad_launch_vehicle</c>) and plays pad bounce <c>aseq</c> + <c>P_launchpad_launch</c>!
/// </summary>
[Title( "Apex Octane Jump Pad" )]
[Category( "Respawn" )]
public sealed class ApexJumpPad : Component
{
	private readonly Dictionary<Guid, TimeSince> _cooldowns = [];
	private SkinnedModelRenderer _renderer;
	private AnimationPlayer _anim;
	private string _deployClip;
	private string _idleClip;
	private bool _clipsChecked;

	protected override void OnStart()
	{
		_renderer = Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
	}

	private void EnsureAnim()
	{
		if ( _clipsChecked ) return;
		_renderer ??= Components.GetInDescendantsOrSelf<SkinnedModelRenderer>();
		if ( !_renderer.IsValid() || _renderer.Model is not { IsError: false } mdl )
			return;
		_clipsChecked = true;
		if ( mdl.GetData<SourceModelSequenceData[]>() is not { Length: > 0 } )
			return;

		var seqs = ModelSequences.Of( mdl );
		_deployClip = seqs.Get( "prop_octane_jump_pad_deploy" )?.Name
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "jump_pad_deploy", StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "idle", StringComparison.OrdinalIgnoreCase )
				&& !s.Name.Contains( "trans", StringComparison.OrdinalIgnoreCase ) )?.Name;
		_idleClip = seqs.Get( "prop_octane_jump_pad_deploy_idle" )?.Name
			?? seqs.All.FirstOrDefault( s => s.Name.Contains( "jump_pad_deploy_idle", StringComparison.OrdinalIgnoreCase ) )?.Name;

		var choices = new List<(string, bool)>();
		if ( !string.IsNullOrEmpty( _idleClip ) ) choices.Add( (_idleClip, true) );
		if ( !string.IsNullOrEmpty( _deployClip ) ) choices.Add( (_deployClip, false) );
		if ( choices.Count == 0 ) return;

		_anim = new AnimationPlayer();
		var initial = !string.IsNullOrEmpty( _deployClip ) ? _deployClip : _idleClip;
		if ( _anim.Ensure( _renderer, choices, initial ) && !string.IsNullOrEmpty( _deployClip ) )
			_anim.Play( _deployClip );
	}

	private void PlayBounce()
	{
		EnsureAnim();
		if ( !string.IsNullOrEmpty( _deployClip ) )
			_anim?.Play( _deployClip );

		var fx = new GameObject( Scene, true, "jumppad_launch_fx" );
		fx.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		fx.WorldPosition = WorldPosition + Vector3.Up * 8f;
		var vp = fx.AddComponent<ApexVfxPlayer>();
		vp.EffectName = "P_launchpad_launch";
		vp.Loop = false;
	}

	protected override void OnUpdate()
	{
		EnsureAnim();
		if ( _anim is null ) return;
		if ( _anim.Finished && !string.IsNullOrEmpty( _idleClip ) && _anim.Current != _idleClip )
			_anim.Play( _idleClip );
		_anim.Tick();
	}

	protected override void OnFixedUpdate()
	{
		var center = WorldPosition + Vector3.Up * 14f;

		// 1. Direct reliable check against Trident Hovercrafts!
		foreach ( var trident in ApexSceneCache.GetTridents( Scene ) )
		{
			if ( !trident.IsValid() ) continue;
			if ( _cooldowns.TryGetValue( trident.GameObject.Id, out var cd ) && cd < 0.75f ) continue;
			var d = trident.WorldPosition - WorldPosition;
			if ( d.WithZ( 0 ).LengthSquared <= 88f * 88f && d.z is >= -20f and <= 75f )
			{
				_cooldowns[trident.GameObject.Id] = 0;
				var horiz = trident.VehicleVelocity.WithZ( 0 );
				var dir = horiz.Length > 40f ? horiz.Normal : trident.WorldRotation.Forward.WithZ( 0 ).Normal;
				trident.Launch( dir * 960f + Vector3.Up * 760f, playPadFx: true );
				PlayBounce();
			}
		}

		// 2. Direct reliable check against ALL Players (launches cleanly whether walking on ground OR falling from midair!)
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || player.IsProxy ) continue;
			if ( _cooldowns.TryGetValue( player.GameObject.Id, out var cd ) && cd < 0.45f ) continue;
			var d = player.WorldPosition - WorldPosition;
			if ( d.WithZ( 0 ).LengthSquared > 56f * 56f || d.z < -18f || d.z > 54f ) continue;

			_cooldowns[player.GameObject.Id] = 0;
			var horiz = player.Body.IsValid() ? player.Body.Velocity.WithZ( 0 ) : player.Velocity.WithZ( 0 );
			if ( horiz.LengthSquared < 900f && player.WishVelocity.WithZ( 0 ).LengthSquared > 900f )
				horiz = player.WishVelocity.WithZ( 0 );
			var sliding = player.IsDucking || Input.Down( "duck" );

			Vector3 launchVel;
			if ( horiz.Length < 45f && !sliding )
			{
				// Stationary / melee bounce -> straight high vertical arc!
				var dir = player.EyeTransform.Forward.WithZ( 0 ).Normal;
				launchVel = dir * 110f + Vector3.Up * 760f;
			}
			else
			{
				var launchDir = horiz.Length > 35f ? horiz.Normal : player.EyeTransform.Forward.WithZ( 0 ).Normal;
				launchVel = sliding
					? launchDir * 980f + Vector3.Up * 415f
					: launchDir * 740f + Vector3.Up * 640f;
			}

			ApexGravityCannon.LaunchPlayer( player, launchVel, liftOffset: 14f );

			// Grant Apex midair double-jump via standalone ApexJumpPadAirState.
			player.Components.GetOrCreate<ApexJumpPadAirState>().Grant();

			PlayBounce();
			ApexMilesPlayer.Play( "JumpPad_LaunchPlayer_1p", player.GameObject, world: false, volume: 0.95f );
		}

		// 3. Also launch physics props / grenades / death boxes touching the pad
		foreach ( var go in Scene.FindInPhysics( new Sphere( center, 44f ) ) )
		{
			if ( go == GameObject || go.Components.GetInAncestorsOrSelf<PlayerController>() is not null ) continue;
			if ( _cooldowns.TryGetValue( go.Id, out var cd ) && cd < 0.55f ) continue;
			if ( go.Components.GetInAncestorsOrSelf<Rigidbody>() is { MotionEnabled: true } rb )
			{
				_cooldowns[go.Id] = 0;
				rb.Velocity = rb.Velocity.WithZ( 0 ) * 1.25f + Vector3.Up * 620f;
				PlayBounce();
				ApexMilesPlayer.PlayAt( "JumpPad_LaunchPlayer_3p", center, 0.9f );
			}
		}
	}
}

/// <summary>
/// Interactive Apex Supply Bin &amp; Care Package: drives exact RPak lid/drawer/door sequences
/// (<c>loot_bin_01_loba_open_top_avt</c>, <c>loot_bin_01_loba_open_bottom_avt</c>, <c>droppod_loot_drop_lifeline_fast</c>,
/// <c>droppod_loot_doors_open</c>), supports sky-descending Lifeline Care Packages with blue sky beacon + thruster landing,
/// and places loot cleanly onto the interior bin shelves / pod trays!
/// </summary>
[Title( "Apex Loot Container" )]
[Category( "Respawn" )]
public sealed class ApexLootContainer : Component, Component.IPressable
{
	[Property] public bool IsCarePackage { get; set; }
	[Property] public bool IsExtendedBin { get; set; }
	[Property] public bool IsLifelinePod { get; set; }
	private bool _opened;
	private bool _extendedOpened;
	private bool _lootPending;
	private bool _extLootPending;
	private TimeSince _sinceOpened;
	private TimeSince _sinceExtOpened;
	private AnimationPlayer _lidAnim;
	private string _openClip;
	private string _openIdleClip;
	private string _openBottomClip;
	private string _openAllIdleClip;
	private string _closedIdleClip;
	private string _dropClip;
	private bool _openIdleQueued;
	private bool _extIdleQueued;

	// Sky-drop descent state for Lifeline / World Care Packages
	private bool _descending;
	private Vector3 _landingPos;
	private ApexLiveBeam _skyBeacon;
	private PointLight _thrusterLight;

	/// <summary>Spawns a Care Package high in the sky with a glowing beacon that rockets down and lands at <paramref name="landingPos"/>!</summary>
	public static GameObject CallCarePackageFromSky( Scene scene, Vector3 landingPos, Rotation rot, bool isLifeline = true )
	{
		if ( !scene.IsValid() ) return null;
		var pod = new GameObject( scene, false, isLifeline ? "r5_lifeline_care_package" : "r5_care_package" );
		pod.WorldPosition = landingPos + Vector3.Up * 2600f;
		pod.WorldRotation = rot;
		var r = pod.AddComponent<SkinnedModelRenderer>();
		var m = pod.AddComponent<MountedModel>();
		m.MountName = "r5";
		m.ModelPath = "mdl/vehicle/droppod_loot/droppod_loot_animated.rmdl";
		m.Renderer = r;
		if ( isLifeline )
			r.MaterialGroup = "Skin 1";
		var col = pod.AddComponent<BoxCollider>();
		col.Center = new Vector3( 0, 0, 48 );
		col.Scale = new Vector3( 64, 64, 96 );
		var bin = pod.AddComponent<ApexLootContainer>();
		bin.IsCarePackage = true;
		bin.IsLifelinePod = isLifeline;
		bin.BeginSkyDescent( landingPos );
		pod.Enabled = true;
		ApexMilesPlayer.PlayAt( "JumpPad_Explo", landingPos, 0.7f );
		return pod;
	}

	internal void BeginSkyDescent( Vector3 landingPos )
	{
		_descending = true;
		_landingPos = landingPos;
	}

	private void EnsureAnimReady()
	{
		if ( _lidAnim is not null ) return;
		var smr = GetComponent<SkinnedModelRenderer>();
		if ( !smr.IsValid() || smr.Model is not { IsValid: true, IsError: false } mdl )
			return;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs.All.Count == 0 ) return;

		string Find( params string[] names )
		{
			foreach ( var n in names )
				if ( seqs.Get( n ) is { } exact ) return exact.Name;
			foreach ( var n in names )
				if ( seqs.All.FirstOrDefault( s => s.Name.Contains( n, StringComparison.OrdinalIgnoreCase ) ) is { } part )
					return part.Name;
			return null;
		}

		if ( IsCarePackage )
		{
			_closedIdleClip = Find( "droppod_loot_closed_idle", "droppod_loot_idle" );
			_dropClip = Find( "droppod_loot_drop_lifeline_fast", "droppod_loot_drop_lifeline", "droppod_loot_drop" );
			_openClip = Find( "droppod_loot_doors_open", "droppod_loot_opening" );
			_openIdleClip = Find( "droppod_loot_open_idle" );
		}
		else
		{
			_closedIdleClip = Find( "loot_bin_01_loba_close_top_avt" );
			_openClip = Find( "loot_bin_01_loba_open_top_avt", "open_top", "open" );
			_openIdleClip = Find( "loot_bin_01_loba_openidle_top_avt", "openidle_top" );
			_openBottomClip = Find( "loot_bin_01_loba_open_bottom_avt", "loot_bin_01_loba_open_all_avt" );
			_openAllIdleClip = Find( "loot_bin_01_loba_openidle_all_avt" );
		}

		var clips = new Dictionary<string, bool>( StringComparer.OrdinalIgnoreCase );
		void Add( string c, bool loop ) { if ( !string.IsNullOrEmpty( c ) && !clips.ContainsKey( c ) ) clips[c] = loop; }
		Add( _closedIdleClip, IsCarePackage );
		Add( _dropClip, false );
		Add( _openClip, false );
		Add( _openIdleClip, true );
		Add( _openBottomClip, false );
		Add( _openAllIdleClip, true );
		if ( clips.Count == 0 ) return;

		var startClip = _closedIdleClip ?? _openClip;
		_lidAnim = new AnimationPlayer();
		if ( _lidAnim.Ensure( smr, clips.Select( kv => (kv.Key, kv.Value) ).ToArray(), startClip ) )
		{
			if ( IsCarePackage && !string.IsNullOrEmpty( _closedIdleClip ) )
				_lidAnim.Play( _closedIdleClip );
			else if ( !IsCarePackage && !string.IsNullOrEmpty( _closedIdleClip ) )
				_lidAnim.Play( _closedIdleClip, rate: 10f ); // Snap cleanly to closed pose on spawn
		}
	}

	protected override void OnUpdate()
	{
		EnsureAnimReady();

		if ( _descending )
		{
			if ( !_skyBeacon.IsValid() && Scene.IsValid() )
			{
				var beaconCol = IsLifelinePod ? new Color( 0.22f, 0.78f, 1.0f ) : new Color( 1.0f, 0.75f, 0.18f );
				_skyBeacon = ApexEffects.CreateLiveBeam( Scene, "r5_care_package_beacon", beaconCol, Color.White, firstPerson: false );
			}
			if ( !_thrusterLight.IsValid() )
			{
				_thrusterLight = AddComponent<PointLight>();
				_thrusterLight.LightColor = (IsLifelinePod ? new Color( 0.25f, 0.85f, 1.0f ) : new Color( 1.0f, 0.55f, 0.15f )) * 6f;
				_thrusterLight.Radius = 380f;
				_thrusterLight.Shadows = false;
			}

			var dt = MathF.Min( Time.Delta, 0.05f );
			var remaining = WorldPosition.z - _landingPos.z;
			// High-speed sky drop with retro-thruster braking right before touchdown!
			var speed = remaining > 420f ? 1950f : MathX.Lerp( 260f, 1950f, remaining / 420f );
			WorldPosition = WorldPosition.WithZ( MathF.Max( _landingPos.z, WorldPosition.z - speed * dt ) );
			_skyBeacon?.SetEndpoints( _landingPos, _landingPos + Vector3.Up * 3600f, outerWidth: 16f, coreWidth: 5f, intensity: 0.75f );

			if ( WorldPosition.z <= _landingPos.z + 0.5f )
			{
				WorldPosition = _landingPos;
				_descending = false;
				if ( _skyBeacon.IsValid() ) _skyBeacon.GameObject.Destroy();
				_skyBeacon = null;
				if ( _thrusterLight.IsValid() ) _thrusterLight.Destroy();
				_thrusterLight = null;
				if ( _lidAnim is not null && !string.IsNullOrEmpty( _dropClip ) )
					_lidAnim.Play( _dropClip, restart: true );
				ApexEffects.SpawnExplosion( Scene, _landingPos + Vector3.Up * 18f, IsLifelinePod ? new Color( 0.25f, 0.85f, 1f ) : new Color( 1f, 0.78f, 0.22f ), 240f, 0.55f );
				ApexMilesPlayer.PlayAt( "JumpPad_Explo", _landingPos, 1.0f );
			}
		}

		if ( _lootPending && _sinceOpened >= 0.32f )
		{
			_lootPending = false;
			SpawnMainLoot();
		}
		if ( _extLootPending && _sinceExtOpened >= 0.30f )
		{
			_extLootPending = false;
			SpawnExtendedLoot();
		}
		if ( _openIdleQueued && _sinceOpened >= 0.85f )
		{
			_openIdleQueued = false;
			if ( !string.IsNullOrEmpty( _openIdleClip ) )
				_lidAnim?.Play( _openIdleClip );
		}
		if ( _extIdleQueued && _sinceExtOpened >= 0.85f )
		{
			_extIdleQueued = false;
			if ( !string.IsNullOrEmpty( _openAllIdleClip ) )
				_lidAnim?.Play( _openAllIdleClip );
		}

		_lidAnim?.Tick();
	}

	protected override void OnDestroy()
	{
		if ( _skyBeacon.IsValid() ) _skyBeacon.GameObject.Destroy();
		_lidAnim?.Dispose();
		_lidAnim = null;
	}

	private static readonly string[] NormalPool =
	[
		"mp_weapon_rspn101", "mp_weapon_vinson", "mp_weapon_hemlok", "mp_weapon_energy_ar",
		"mp_weapon_nemesis", "mp_weapon_r97", "mp_weapon_car", "mp_weapon_volt_smg",
		"mp_weapon_alternator_smg", "mp_weapon_pdw", "mp_weapon_wingman", "mp_weapon_peacekeeper",
		"mp_weapon_mastiff", "mp_weapon_eva8", "mp_weapon_dmr", "mp_weapon_sentinel", "mp_weapon_lstar",
		"r5_frag_grenade", "r5_arc_star", "r5_thermite_grenade"
	];

	private static readonly string[] CarePackagePool =
	[
		"mp_weapon_sniper", "mp_weapon_bow", "mp_weapon_sheila", "mp_weapon_epg",
		"mp_weapon_throwingknife", "r5_heirloom_wraith", "r5_heirloom_titansword", "r5_heirloom_powersword"
	];

	bool IPressable.CanPress( IPressable.Event e ) => !_descending && (!_opened || (IsExtendedBin && !_extendedOpened));
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => _descending ? null : new(
		IsCarePackage ? (IsLifelinePod ? "Open Lifeline Care Package" : "Open Care Package")
			: (_opened && IsExtendedBin ? "Open Secret Compartment" : "Open Supply Bin"),
		"inventory_2", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _descending ) return false;
		EnsureAnimReady();

		if ( _opened )
		{
			if ( !IsExtendedBin || _extendedOpened ) return false;
			_extendedOpened = true;
			_sinceExtOpened = 0;
			_extLootPending = true;
			_extIdleQueued = true;
			if ( _lidAnim is not null && !string.IsNullOrEmpty( _openBottomClip ) )
				_lidAnim.Play( _openBottomClip, restart: true );
			ApexMilesPlayer.PlayAt( "Door_Lootbin_Open_Gold", WorldPosition, 0.9f );
			return true;
		}
		_opened = true;
		_sinceOpened = 0;
		_lootPending = true;
		_openIdleQueued = true;

		if ( _lidAnim is not null && !string.IsNullOrEmpty( _openClip ) )
			_lidAnim.Play( _openClip, restart: true );

		ApexMilesPlayer.PlayAt( IsCarePackage ? "Door_Lootbin_Open_Gold" : "Door_Lootbin_Open", WorldPosition, 1.0f );
		ApexEffects.SpawnExplosion( Scene, WorldPosition + Vector3.Up * (IsCarePackage ? 42f : 28f), IsCarePackage ? new Color( 0.25f, 0.85f, 1f ) : new Color( 0.35f, 0.85f, 1f ), 95f, 0.28f );
		return true;
	}

	private void SpawnMainLoot()
	{
		if ( !Scene.IsValid() ) return;
		if ( IsCarePackage )
		{
			var smr = GetComponent<SkinnedModelRenderer>();
			Vector3 SlotPos( string attName, float yawDeg )
			{
				if ( smr.IsValid() && smr.GetAttachment( attName ) is { } tx )
					return tx.Position + Vector3.Up * 6f;
				var dir = (WorldRotation * Rotation.FromYaw( yawDeg )).Forward;
				return WorldPosition + dir * 34f + Vector3.Up * 44f;
			}
			// 3 iconic Care Package side slots: Left = Armor/Helmet, Center = Mythic Weapon, Right = High-Tier Heal/Attachment
			var leftPos = SlotPos( "LOOT_L_MID", -120f );
			var centerPos = SlotPos( "LOOT_C_MID", 0f );
			var rightPos = SlotPos( "LOOT_R_MID", 120f );

			var gearId = IsLifelinePod
				? (Random.Shared.Float() < 0.65f ? "armor_lv4" : "armor_lv3")
				: (Random.Shared.Float() < 0.55f ? "armor_lv5" : "helmet_lv4");
			SpawnSettledLoot( gearId, leftPos, WorldRotation );

			var wName = CarePackagePool[Random.Shared.Next( CarePackagePool.Length )];
			var wPrefab = GameObject.GetPrefab( $"mount://r5/entities/items/spawn_{wName}.prefab" )
				?? GameObject.GetPrefab( $"mount://r5/entities/items/{wName}.prefab" );
			if ( wPrefab.IsValid() )
			{
				var spawned = wPrefab.Clone( new CloneConfig { Transform = new Transform( centerPos, WorldRotation ), StartEnabled = true } );
				if ( spawned.GetComponent<Rigidbody>() is { } rb ) rb.Velocity = Vector3.Up * 15f;
			}

			var medId = Random.Shared.Float() < 0.55f ? "cons_phoenix" : "cons_battery";
			SpawnSettledLoot( medId, rightPos, WorldRotation );
			return;
		}

		// Authentic Supply Bin 3-slot interior shelf placement (no flinging items off the bin!)
		Vector3[] slots =
		[
			WorldTransform.PointToWorld( new Vector3( 2f, -32f, 38f ) ),
			WorldTransform.PointToWorld( new Vector3( 2f, 0f, 38f ) ),
			WorldTransform.PointToWorld( new Vector3( 2f, 32f, 38f ) ),
		];

		// Slot 0: Apex Weapon
		var gunName = NormalPool[Random.Shared.Next( NormalPool.Length )];
		var gunPrefab = GameObject.GetPrefab( $"mount://r5/entities/items/spawn_{gunName}.prefab" )
			?? GameObject.GetPrefab( $"mount://r5/entities/items/{gunName}.prefab" );
		if ( gunPrefab.IsValid() )
		{
			var gunGo = gunPrefab.Clone( new CloneConfig { Transform = new Transform( slots[0], WorldRotation ), StartEnabled = true } );
			if ( gunGo.GetComponent<Rigidbody>() is { } rb ) { rb.Velocity = Vector3.Zero; rb.AngularVelocity = Vector3.Zero; }
		}

		// Slot 1: Armor / Helmet / Meds
		var item = ApexLoot.SpawnTieredLoot( Scene, slots[1], WorldRotation, ApexLootRarity.Common );
		if ( item.IsValid() && item.GetComponent<Rigidbody>() is { } itemRb )
		{
			itemRb.Velocity = Vector3.Zero;
			itemRb.AngularVelocity = Vector3.Zero;
		}

		// Slot 2: Attachment or Ordnance
		var attach = ApexAttachments.Catalog[Random.Shared.Next( ApexAttachments.Catalog.Length )];
		var attGo = ApexAttachments.SpawnDrop( Scene, attach.Id, slots[2], WorldRotation );
		if ( attGo.IsValid() && attGo.GetComponent<Rigidbody>() is { } attRb )
		{
			attRb.Velocity = Vector3.Zero;
			attRb.AngularVelocity = Vector3.Zero;
		}
	}

	private void SpawnExtendedLoot()
	{
		if ( !Scene.IsValid() ) return;
		var s0 = WorldTransform.PointToWorld( new Vector3( 16f, -18f, 18f ) );
		var s1 = WorldTransform.PointToWorld( new Vector3( 16f, 18f, 18f ) );
		var g0 = ApexLoot.SpawnTieredLoot( Scene, s0, WorldRotation, ApexLootRarity.Epic, forceSupportItem: true );
		var g1 = ApexLoot.SpawnTieredLoot( Scene, s1, WorldRotation, ApexLootRarity.Rare, forceSupportItem: true );
		if ( g0.IsValid() && g0.GetComponent<Rigidbody>() is { } rb0 ) rb0.Velocity = Vector3.Up * 8f;
		if ( g1.IsValid() && g1.GetComponent<Rigidbody>() is { } rb1 ) rb1.Velocity = Vector3.Up * 8f;
	}

	private void SpawnSettledLoot( string lootId, Vector3 pos, Rotation rot )
	{
		var go = ApexLoot.SpawnItem( Scene, lootId, pos, rot );
		if ( go.IsValid() && go.GetComponent<Rigidbody>() is { } rb )
			rb.Velocity = Vector3.Up * 15f;
	}
}

/// <summary>Caustic Nox Gas Trap: triggers when enemies approach or when shot, emitting a toxic green cloud.</summary>
[Title( "Apex Caustic Nox Gas Trap" )]
[Category( "Respawn" )]
public sealed class ApexCausticTrap : Component, Component.IDamageable
{
	private bool _active;
	private TimeSince _activeTime;
	private TimeSince _damageTick;
	private PointLight _light;
	private GameObject _cloudGo;
	private ModelRenderer _cloudRenderer;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		Trigger();
	}

	private void Trigger()
	{
		if ( _active ) return;
		_active = true;
		_activeTime = 0;
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.45f, 1f, 0.2f ) * 3.5f;
		_light.Radius = 260f;
		_light.Shadows = false;

		_cloudGo = new GameObject( GameObject, true, "nox_gas_cloud" );
		_cloudGo.LocalPosition = Vector3.Up * 42f;
		_cloudRenderer = _cloudGo.AddComponent<ModelRenderer>();
		_cloudRenderer.Model = ApexEffects.GetFlameSpriteModel();
		_cloudRenderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		_cloudRenderer.Tint = new Color( 0.45f, 0.95f, 0.18f, 0.35f );

		ApexMilesPlayer.PlayAt( "Caustic_Gas_Trap_Deactivate", WorldPosition, 1.0f );
	}

	protected override void OnUpdate()
	{
		if ( !_active )
		{
			foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 130f ) ) )
			{
				if ( go.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is { Health: > 0 } )
				{
					Trigger();
					break;
				}
			}
			return;
		}

		if ( _activeTime >= 8f )
		{
			GameObject.Destroy();
			return;
		}

		var fade = Math.Clamp( (8f - _activeTime) / 1.5f, 0f, 1f );
		var pulse = 0.85f + 0.15f * MathF.Sin( Time.Now * 5f );
		if ( _light.IsValid() )
			_light.LightColor = new Color( 0.45f, 1f, 0.2f ) * (3.5f * fade * pulse);
		if ( _cloudGo.IsValid() && _cloudRenderer.IsValid() )
		{
			_cloudGo.LocalScale = new Vector3( 110f * pulse );
			_cloudGo.LocalRotation = Rotation.FromYaw( Time.Now * 22f );
			_cloudRenderer.Tint = new Color( 0.45f, 0.95f, 0.18f, 0.35f * fade );
		}

		if ( _damageTick >= 0.5f )
		{
			_damageTick = 0;
			foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition + Vector3.Up * 36f, 155f ) ) )
			{
				if ( go.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is { Health: > 0 } npc
					&& npc.GameObject.Components.GetInAncestorsOrSelf<IDamageable>() is { } dmg )
					dmg.OnDamage( new DamageInfo( 9f, GameObject, GameObject ) { Position = WorldPosition } );
			}
		}
	}
}

/// <summary>Lifeline D.O.C. Heal Drone: hovers in place and heals nearby players.</summary>
[Title( "Apex Lifeline Heal Drone" )]
[Category( "Respawn" )]
public sealed class ApexHealDrone : Component
{
	private Vector3 _basePos;
	private TimeSince _healTick;
	private PointLight _light;

	protected override void OnStart()
	{
		_basePos = WorldPosition;
		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.2f, 0.95f, 0.85f ) * 2.5f;
		_light.Radius = 170f;
		_light.Shadows = false;
	}

	protected override void OnUpdate()
	{
		WorldPosition = _basePos + Vector3.Up * (MathF.Sin( Time.Now * 2.5f ) * 5f);
		WorldRotation = Rotation.FromYaw( Time.Now * 25f );

		if ( _healTick >= 0.35f )
		{
			_healTick = 0;
			foreach ( var go in Scene.FindInPhysics( new Sphere( WorldPosition, 150f ) ) )
			{
				if ( go.Components.GetInAncestorsOrSelf<PlayerController>() is { } player )
				{
					ApexPlayerSystems.EnsureForPlayer( player );
					ApexEffects.SpawnTracer( Scene, WorldPosition + Vector3.Up * 20f, player.WorldPosition + Vector3.Up * 44f, ApexAmmoTheme.Energy );
				}
			}
		}
	}
}

/// <summary>Apex Death Box: press E to refill ammo.</summary>
[Title( "Apex Death Box" )]
[Category( "Respawn" )]
public sealed class ApexDeathBox : Component, Component.IPressable
{
	[Property] public ApexArmorTier StoredArmor { get; set; } = ApexArmorTier.Rare;

	bool IPressable.CanPress( IPressable.Event e ) => true;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new( "Loot Death Box (Refill Ammo)", "backpack", null );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
		if ( !player.IsValid() ) return false;

		ApexPlayerSystems.EnsureForPlayer( player );

		var inv = player.Components.GetInAncestorsOrSelf<BaseInventoryComponent>();
		foreach ( var weapon in player.GetComponentsInChildren<BaseCombatWeapon>( true ) )
		{
			if ( weapon.PrimaryClipSize > 0 )
			{
				weapon.Clip1 = weapon.PrimaryClipSize;
				inv?.GiveAmmo( weapon.PrimaryAmmoType, weapon.PrimaryClipSize * 6 );
			}
		}
		ApexMilesPlayer.Play( "Door_Lootbin_Open", GameObject, world: false, volume: 0.8f );
		return true;
	}
}

/// <summary>Crafting Replicator: press E to craft a random Apex weapon.</summary>
[Title( "Apex Crafting Replicator" )]
[Category( "Respawn" )]
public sealed class ApexReplicator : Component, Component.IPressable
{
	private TimeSince _cooldown = 10f;
	private static readonly string[] CraftPool =
	[
		"mp_weapon_rspn101", "mp_weapon_vinson", "mp_weapon_r97", "mp_weapon_wingman",
		"mp_weapon_sniper", "mp_weapon_energy_shotgun", "mp_weapon_sheila", "mp_weapon_epg"
	];

	bool IPressable.CanPress( IPressable.Event e ) => _cooldown >= 1.5f;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Craft Weapon", "build", null );

	bool IPressable.Press( IPressable.Event e )
	{
		if ( _cooldown < 1.5f ) return false;
		_cooldown = 0;
		var pick = CraftPool[Random.Shared.Next( CraftPool.Length )];
		var prefab = GameObject.GetPrefab( $"mount://r5/entities/weapons/{pick}.prefab" );
		if ( prefab is not null )
		{
			var pos = WorldPosition + WorldRotation.Forward * 45f + Vector3.Up * 44f;
			prefab.Clone( new CloneConfig { Transform = new Transform( pos, WorldRotation ), StartEnabled = true } );
			ApexEffects.SpawnExplosion( Scene, pos, new Color( 0.25f, 0.85f, 1f ), 70f, 0.25f );
			ApexMilesPlayer.PlayAt( "Door_Lootbin_Open_Gold", pos, 0.9f );
		}
		return true;
	}
}

/// <summary>Collectible Apex Nessie plushie: press E or shoot it to make it squeak and hop!</summary>
[Title( "Apex Nessie" )]
[Category( "Respawn" )]
public sealed class ApexNessie : Component, Component.IPressable, Component.IDamageable
{
	bool IPressable.CanPress( IPressable.Event e ) => true;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Boop Nessie!", "pets", null );

	bool IPressable.Press( IPressable.Event e )
	{
		Hop();
		return true;
	}

	void IDamageable.OnDamage( in DamageInfo damage ) => Hop();

	private void Hop()
	{
		ApexMilesPlayer.PlayAt( "FiringRangeMu1_S20_1_Nessie_EasterEgg_PickUp_Anim_1p", WorldPosition, 1.0f );
		if ( GetComponent<Rigidbody>() is { } rb )
			rb.ApplyImpulse( Vector3.Up * 180f + Vector3.Random.WithZ( 0 ) * 40f );
	}
}

/// <summary>
/// Continuously rotating map platform (e.g. Olympus Grow Towers *37/*38 and func_rotating machinery).
/// Rotates both visuals and child props (loot bins) smoothly and carries grounded players standing on its decks.
/// </summary>
[Title( "Apex Rotating Platform" )]
[Category( "Respawn" )]
public sealed class ApexRotatingPlatform : Component
{
	[Property] public float DegreesPerSecond { get; set; } = 6f;
	[Property] public Vector3 RotationAxis { get; set; } = Vector3.Up;
	[Property] public float CarryRadius { get; set; } = 1150f;
	[Property] public float CarryMinZ { get; set; } = -1320f;
	[Property] public float CarryMaxZ { get; set; } = 1320f;

	protected override void OnFixedUpdate()
	{
		if ( MathF.Abs( DegreesPerSecond ) < 1e-3f )
			return;

		var axis = RotationAxis.LengthSquared > 1e-4f ? RotationAxis.Normal : Vector3.Up;
		var deltaDeg = DegreesPerSecond * Time.Delta;
		var deltaRot = Rotation.FromAxis( axis, deltaDeg );
		var pivot = WorldPosition;
		WorldRotation = deltaRot * WorldRotation;

		if ( CarryRadius <= 0f || Scene is null )
			return;

		var deltaYaw = MathF.Abs( axis.z ) > 0.7f ? deltaDeg * MathF.Sign( axis.z ) : 0f;
		var r2 = CarryRadius * CarryRadius;
		foreach ( var player in ApexSceneCache.GetPlayers( Scene ) )
		{
			if ( !player.IsValid() || !player.IsOnGround )
				continue;
			// Only carry players whose actual GroundObject is part of this rotating hierarchy (never grab players
			// standing on static props above a rotating sub-model or double-carry when PlayerController tracks it natively).
			var ground = player.GroundObject;
			if ( !ground.IsValid() || (ground != GameObject && !ground.IsDescendant( GameObject )) )
				continue;
			if ( player.GroundIsDynamic )
				continue;
			var rel = player.WorldPosition - pivot;
			if ( rel.z < CarryMinZ || rel.z > CarryMaxZ )
				continue;
			if ( rel.x * rel.x + rel.y * rel.y > r2 )
				continue;

			var rotated = deltaRot * rel;
			player.WorldPosition += rotated - rel;
			if ( MathF.Abs( deltaYaw ) > 1e-5f && !player.RotateWithGround )
				player.EyeAngles = player.EyeAngles with { yaw = player.EyeAngles.yaw + deltaYaw };
		}
	}
}

/// <summary>
/// Triggers a one-shot native Source 2 HDR GGX runtime bake on its <see cref="EnvmapProbe"/> after
/// <see cref="ApexStaticPropLoader"/> has finished spawning the map's static props, strictly serializing
/// bakes to at most one probe every few frames so Borealis's per-frame view-pass budget is never exceeded
/// and ongoing runtime cost is zero.
/// </summary>
[Title( "Apex Envmap Binder" ), Category( "Respawn" )]
public sealed class ApexEnvmapBinder : Component
{
	[Property] public string MapName { get; set; }
	[Property] public int CubeIndex { get; set; } = -1;
	[Property] public float TintScale { get; set; } = 1.25f;
	[Property] public float BakeDelay { get; set; } = 0.15f;
	[Property] public bool HighRes { get; set; }
	[Property] public float CaptureZFar { get; set; } = 32768f;

	// Global per-frame bake gate so a frame hitch can never cause multiple 6-face cubemap probes to bake in one frame.
	private static int _lastBakeFrame = -100;
	private static int _frameCounter;
	private static float _lastFrameTime = -1f;

	private int _framesAlive;
	private float _age;
	private bool _baked;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer )
		{
			Enabled = false;
			return;
		}

		// Keep the probe disabled until static props, skybox, and lights have spawned in OnStart.
		var probe = Components.Get<EnvmapProbe>( FindMode.EverythingInSelf );
		if ( probe.IsValid() )
			probe.Enabled = false;
	}

	protected override void OnUpdate()
	{
		if ( _baked || Application.IsDedicatedServer )
			return;

		// Advance a monotonic frame counter once per engine frame across all active binders.
		if ( Time.Now != _lastFrameTime )
		{
			_lastFrameTime = Time.Now;
			_frameCounter++;
		}

		_framesAlive++;
		_age += Time.Delta;

		// Wait until Scene finishes loading, static props spawn (4+ frames + BakeDelay),
		// and strictly allow at most 1 cubemap bake every 4 frames.
		if ( !Scene.IsValid() || Scene.IsLoading || _framesAlive < 4 || _age < BakeDelay )
			return;
		if ( _frameCounter - _lastBakeFrame < 4 )
			return;

		var probe = Components.Get<EnvmapProbe>( FindMode.EverythingInSelf );
		if ( !probe.IsValid() )
		{
			_baked = true;
			Enabled = false;
			return;
		}

		if ( HighRes && Scene.IsValid() )
		{
			// Guarantee the map-wide outdoor cubemap camera sits in open sky-visible air above terrain/rooftops
			// (never underground or trapped inside a rock/floor where all 6 cubemap faces would render black).
			var p = WorldPosition;
			var skyStart = p + Vector3.Up * 8000f;
			var skyEnd = p - Vector3.Up * 8000f;
			var tr = Scene.Trace.Ray( skyStart, skyEnd ).WithoutTags( "player", "viewmodel", "trigger" ).Run();
			if ( tr.Hit && tr.EndPosition.z + 256f > p.z )
			{
				var lifted = tr.EndPosition + Vector3.Up * 512f;
				var delta = p - lifted;
				WorldPosition = lifted;
				probe.Bounds = new BBox( probe.Bounds.Mins + delta, probe.Bounds.Maxs + delta );
			}
		}

		probe.Mode = EnvmapProbe.EnvmapProbeMode.Realtime;
		probe.UpdateStrategy = EnvmapProbe.CubemapDynamicUpdate.OnEnabled;
		probe.Resolution = HighRes ? EnvmapProbe.CubemapResolution.Medium : EnvmapProbe.CubemapResolution.Small;
		probe.DelayBetweenUpdates = 0f;
		probe.FrameInterval = 1;
		probe.ZNear = HighRes ? 32f : 16f;
		probe.ZFar = CaptureZFar > 512f ? CaptureZFar : (HighRes ? 65536f : 32768f);
		if ( probe.Priority < 0 )
			probe.Priority = 0;
		probe.RenderExcludeTags.Add( "player" );
		probe.RenderExcludeTags.Add( "viewmodel" );
		if ( TintScale > 0.05f )
			probe.TintColor = (Color.White * TintScale).WithAlpha( 1f );

		// Toggle off->on so EnvmapProbe reliably executes a fresh one-shot GPU cubemap bake with all static props present.
		probe.Enabled = false;
		probe.Enabled = true;

		_lastBakeFrame = _frameCounter;
		_baked = true;
		Enabled = false;
	}
}

/// <summary>
/// Retains procedural BSP 3D LightProbeVolume atlas textures in memory across SceneFile serialization/deserialization
/// (and CleanupSystem map resets) and rebinds them onto every child <see cref="LightProbeVolume"/> on load so
/// probe-lit static props and viewmodels never lose their indirect lighting and collapse to pitch black shadows.
/// </summary>
[Title( "Apex Light Probe Binder" ), Category( "Respawn" ), Hide]
public sealed class ApexLightProbeBinder : Component
{
	internal readonly record struct VolumeBinding( Texture Light, Texture Indices, Texture Scalars, float AtlasZOffset, float AtlasZScale );

	private static readonly object Sync = new();
	private static string _activeMap;
	private static IDisposable _activeAtlasOwner;
	private static Dictionary<string, VolumeBinding> _activeBindings = new( StringComparer.OrdinalIgnoreCase );

	[Property] public string MapName { get; set; }

	internal static void Register( string mapName, IDisposable atlasOwner, Dictionary<string, VolumeBinding> bindings )
	{
		lock ( Sync )
		{
			if ( !string.Equals( _activeMap, mapName, StringComparison.OrdinalIgnoreCase ) )
				_activeAtlasOwner?.Dispose();
			_activeMap = mapName;
			_activeAtlasOwner = atlasOwner;
			_activeBindings = bindings;
		}
	}

	protected override void OnEnabled()
	{
		RebindAll();
	}

	protected override void OnStart()
	{
		RebindAll();
	}

	private void RebindAll()
	{
		if ( Application.IsDedicatedServer || string.IsNullOrEmpty( MapName ) )
			return;

		Dictionary<string, VolumeBinding> map;
		lock ( Sync )
		{
			if ( !string.Equals( _activeMap, MapName, StringComparison.OrdinalIgnoreCase ) || _activeBindings.Count == 0 )
				return;
			map = _activeBindings;
		}

		var rebound = 0;
		foreach ( var vol in Components.GetAll<LightProbeVolume>( FindMode.EverythingInSelfAndDescendants ) )
		{
			if ( !vol.IsValid() || vol.GameObject is null ) continue;
			if ( !map.TryGetValue( vol.GameObject.Name, out var b ) ) continue;
			if ( b.Light is null || !b.Light.IsValid ) continue;

			var needsRebind = vol.Texture is null || !vol.Texture.IsValid || vol.Texture.IsError || vol.Texture.Depth <= 1
				|| vol.IndicesTexture is null || !vol.IndicesTexture.IsValid
				|| vol.ScalarsTexture is null || !vol.ScalarsTexture.IsValid;
			if ( !needsRebind ) continue;

			vol.Texture = b.Light;
			vol.IndicesTexture = b.Indices;
			vol.ScalarsTexture = b.Scalars;
			vol.AtlasZOffset = b.AtlasZOffset;
			vol.AtlasZScale = b.AtlasZScale;
			// Toggle off->on so the native SceneLightProbeVolume picks up the rebound 3D atlas handles immediately.
			if ( vol.Enabled )
			{
				vol.Enabled = false;
				vol.Enabled = true;
			}
			rebound++;
		}

		if ( rebound > 0 )
			Log.Info( $"Apex Legends {MapName}: rebound {rebound} LightProbeVolume 3D atlases after scene load." );
	}
}

/// <summary>
/// Authentic Rampart Amped Cover: deploys via real RPak animations (<c>prop_rampart_wall_unfold</c> →
/// <c>prop_rampart_wall_extend_arms</c> → <c>prop_rampart_wall_activate</c> → <c>prop_rampart_wall_activeidle</c>),
/// projects a one-way upper energy barrier (175 HP: blocks enemy incoming fire on the amber front face and
/// amps outgoing shots +20% through the cyan-blue back face), and keeps the 400 HP lower ballistic wall standing if shattered!
/// </summary>
[Title( "Apex Rampart Amped Cover" ), Category( "Respawn" )]
public sealed class ApexAmpedCover : Component, Component.IDamageable, Component.IPressable
{
	private enum WallPhase { Building, Active, ShieldBroken, Destroying }

	private static Model _barrierModel;
	private static Material _frontMat;
	private static Material _backMat;

	[Property] public float BaseHp { get; set; } = 400f;
	[Property] public float UpperShieldHp { get; set; } = 175f;
	public bool IsUpperShieldActive => _phase == WallPhase.Active && UpperShieldHp > 0f;

	private WallPhase _phase = WallPhase.Building;
	private TimeSince _phaseTime;
	private AnimationPlayer _anim;
	private SkinnedModelRenderer _smr;
	private GameObject _frontPanel;
	private GameObject _backPanel;
	private ModelRenderer _frontMr;
	private ModelRenderer _backMr;
	private PointLight _light;
	private float _flashAlpha;
	private bool _extendedPlayed;

	private const float BarrierHalfWidth = 54f;
	private const float BarrierMinZ = 39f;
	private const float BarrierMaxZ = 80f;
	private const float BuildDuration = 2.2f;

	protected override void OnStart()
	{
		_smr = GetComponent<SkinnedModelRenderer>();
		_phase = WallPhase.Building;
		_phaseTime = 0;

		_light = AddComponent<PointLight>();
		_light.LightColor = new Color( 0.25f, 0.85f, 1.0f ) * 2.5f;
		_light.Radius = 150f;
		_light.Shadows = false;
		ApexMilesPlayer.PlayAt( "UI_InGame_Inventory_Select", WorldPosition, 0.85f );
	}

	private void EnsureAnim()
	{
		if ( _anim is not null || !_smr.IsValid() || _smr.Model is not { IsValid: true, IsError: false } mdl )
			return;
		var seqs = ModelSequences.Of( mdl );
		if ( seqs.All.Count == 0 ) return;
		var list = new List<(string, bool)>();
		void Add( string n, bool loop ) { if ( seqs.Get( n ) is not null ) list.Add( (n, loop) ); }
		Add( "prop_rampart_wall_unfold", false );
		Add( "prop_rampart_wall_extend_arms", false );
		Add( "prop_rampart_wall_activate", false );
		Add( "prop_rampart_wall_extended_idle", true );
		Add( "prop_rampart_wall_activeidle", true );
		Add( "prop_rampart_wall_extended_damage_idle", true );
		Add( "prop_rampart_wall_destroy", false );
		if ( list.Count == 0 ) return;

		_anim = new AnimationPlayer();
		if ( _anim.Ensure( _smr, list.ToArray(), list[0].Item1 ) )
			_anim.Play( list[0].Item1, restart: true );
	}

	private static void EnsureBarrierVisuals()
	{
		if ( _barrierModel is { IsValid: true } && _frontMat is not null && _backMat is not null )
			return;

		Material MakeBarrierMat( string name, Vector4 color )
		{
			var m = Material.Create( $"respawn/r5/fx/{name}.vmat", "shaders/respawn/r5_model.shader", anonymous: false );
			m.SetFeature( "F_ADDITIVE", 1 );
			m.SetFeature( "F_DOUBLE_SIDED", 0 );
			m.Set( "g_bR2Additive", true );
			m.Set( "g_flR2Unlit", 1f );
			m.Set( "g_flUseColorAlpha", 1f );
			m.Set( "g_tColor", BuildBarrierTexture() );
			m.Set( "g_tNormal", Texture.White );
			m.Set( "g_tGloss", Texture.Black );
			m.Set( "g_tSpecular", Texture.Black );
			m.Set( "g_tOcclusion", Texture.White );
			m.Set( "g_tCavity", Texture.White );
			m.Set( "g_tEmissive", Texture.Black );
			m.Set( "g_tEmissiveMultiply", Texture.White );
			m.Set( "g_tUvDistortion", Texture.White );
			m.Set( "g_tOpacity", Texture.White );
			m.Set( "g_tBlendMod", Texture.White );
			m.Set( "g_tDetail", Texture.White );
			m.Set( "g_tDetail2", Texture.White );
			m.Set( "g_tDetailNormal", Texture.White );
			m.Set( "g_tDetailNormal2", Texture.White );
			m.Set( "g_vR5UvFlags", Vector4.Zero );
			m.Set( "g_vR5OpFlags", new Vector4( 0f, 0f, 1f, 0f ) );
			m.Set( "g_vR2AlbedoTint", color );
			m.Set( "g_vR2EmissiveTint", Vector4.Zero );
			return m;
		}

		_frontMat = MakeBarrierMat( "amped_front", new Vector4( 1.0f, 0.42f, 0.08f, 0.72f ) );
		_backMat = MakeBarrierMat( "amped_back", new Vector4( 0.20f, 0.85f, 1.0f, 0.62f ) );

		// Single-sided quad facing +X, spanning Y in [-0.5, 0.5], Z in [-0.5, 0.5]
		var verts = new List<Vertex>
		{
			new( new Vector3( 0, -0.5f, -0.5f ), Vector3.Forward, Vector3.Left, new Vector4( 0, 1, 0, 0 ) ),
			new( new Vector3( 0,  0.5f, -0.5f ), Vector3.Forward, Vector3.Left, new Vector4( 1, 1, 0, 0 ) ),
			new( new Vector3( 0,  0.5f,  0.5f ), Vector3.Forward, Vector3.Left, new Vector4( 1, 0, 0, 0 ) ),
			new( new Vector3( 0, -0.5f,  0.5f ), Vector3.Forward, Vector3.Left, new Vector4( 0, 0, 0, 0 ) ),
		};
		var mesh = new Mesh( _frontMat );
		mesh.CreateVertexBuffer( 4, verts );
		mesh.CreateIndexBuffer( 6, new int[] { 0, 1, 2, 0, 2, 3 } );
		var bounds = new BBox( new Vector3( -0.1f, -0.5f, -0.5f ), new Vector3( 0.1f, 0.5f, 0.5f ) );
		mesh.Bounds = bounds;
		_barrierModel = Model.Builder.WithName( "respawn/r5/fx/amped_barrier.vmdl" ).AddMesh( mesh ).WithViewBounds( bounds ).Create();
	}

	private static Texture _barrierTex;
	private static Texture BuildBarrierTexture()
	{
		if ( _barrierTex is { IsValid: true } ) return _barrierTex;
		const int w = 128, h = 64;
		var data = new byte[w * h * 4];
		for ( int y = 0; y < h; y++ )
		{
			float v = (y + 0.5f) / h;
			for ( int x = 0; x < w; x++ )
			{
				float u = (x + 0.5f) / w;
				// Crisp Apex Amped Cover energy barrier: glowing frame + animated chevron/hex plasma fill!
				var border = (u < 0.035f || u > 0.965f || v < 0.07f || v > 0.93f) ? 1.0f : 0f;
				var scan = 0.44f + 0.14f * MathF.Sin( v * MathF.PI * 18f );
				var chev = 0.16f * MathF.Sin( (u * 14f + MathF.Abs( v - 0.5f ) * 6f) * MathF.PI );
				var lum = Math.Clamp( MathF.Max( border, scan + chev ), 0f, 1f );
				var b = (byte)(lum * 255f);
				var idx = (y * w + x) * 4;
				data[idx] = b; data[idx + 1] = b; data[idx + 2] = b; data[idx + 3] = b;
			}
		}
		return _barrierTex = new Texture2DBuilder().WithFormat( ImageFormat.RGBA8888 ).WithSize( w, h ).WithData( data ).WithStaticUsage().Finish();
	}

	private void SpawnEnergyBarrier()
	{
		if ( Application.IsDedicatedServer || _frontPanel.IsValid() ) return;
		EnsureBarrierVisuals();
		var h = BarrierMaxZ - BarrierMinZ;
		var midZ = (BarrierMinZ + BarrierMaxZ) * 0.5f;

		// Front (+X) amber-orange enemy-blocking barrier face
		_frontPanel = new GameObject( GameObject, true, "amped_barrier_front" );
		_frontPanel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_frontPanel.LocalPosition = new Vector3( 2.5f, 0f, midZ );
		_frontPanel.LocalRotation = Rotation.Identity;
		_frontPanel.LocalScale = new Vector3( 1f, BarrierHalfWidth * 2f, h );
		_frontMr = _frontPanel.AddComponent<ModelRenderer>();
		_frontMr.Model = _barrierModel;
		_frontMr.MaterialOverride = _frontMat;
		_frontMr.RenderType = ModelRenderer.ShadowRenderType.Off;

		// Back (-X) electric cyan-blue friendly amped barrier face
		_backPanel = new GameObject( GameObject, true, "amped_barrier_back" );
		_backPanel.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_backPanel.LocalPosition = new Vector3( -2.5f, 0f, midZ );
		_backPanel.LocalRotation = Rotation.FromYaw( 180f );
		_backPanel.LocalScale = new Vector3( 1f, BarrierHalfWidth * 2f, h );
		_backMr = _backPanel.AddComponent<ModelRenderer>();
		_backMr.Model = _barrierModel;
		_backMr.MaterialOverride = _backMat;
		_backMr.RenderType = ModelRenderer.ShadowRenderType.Off;
	}

	private void DestroyEnergyBarrier()
	{
		if ( _frontPanel.IsValid() ) _frontPanel.Destroy();
		if ( _backPanel.IsValid() ) _backPanel.Destroy();
		_frontPanel = null;
		_backPanel = null;
		_frontMr = null;
		_backMr = null;
	}

	protected override void OnUpdate()
	{
		EnsureAnim();
		_anim?.Tick();

		if ( _flashAlpha > 0f )
			_flashAlpha = MathF.Max( 0f, _flashAlpha - Time.Delta * 4f );

		if ( _phase == WallPhase.Building )
		{
			if ( !_extendedPlayed && _phaseTime >= 0.9f )
			{
				_extendedPlayed = true;
				_anim?.Play( "prop_rampart_wall_extend_arms", restart: true );
			}
			if ( _phaseTime >= BuildDuration )
			{
				_phase = WallPhase.Active;
				_phaseTime = 0;
				_anim?.Play( "prop_rampart_wall_extended_idle" );
				SpawnEnergyBarrier();
				ApexEffects.SpawnShieldCrack( Scene, WorldPosition + Vector3.Up * 62f, new Color( 0.25f, 0.88f, 1.0f ) );
				ApexMilesPlayer.PlayAt( "Door_Lootbin_Open", WorldPosition, 0.75f );
			}
		}
		else if ( _phase == WallPhase.Active )
		{
			var hpFrac = Math.Clamp( UpperShieldHp / 175f, 0.2f, 1f );
			var pulse = 0.88f + 0.12f * MathF.Sin( Time.Now * 6f ) + _flashAlpha * 0.6f;
			if ( _frontMr.IsValid() )
				_frontMr.Tint = Color.Lerp( new Color( 1.0f, 0.22f, 0.08f ), new Color( 1.0f, 0.50f, 0.14f ), hpFrac ).WithAlpha( Math.Clamp( 0.65f * pulse, 0f, 1f ) );
			if ( _backMr.IsValid() )
				_backMr.Tint = new Color( 0.25f, 0.88f, 1.0f ).WithAlpha( Math.Clamp( 0.58f * pulse, 0f, 1f ) );
			if ( _light.IsValid() )
				_light.LightColor = new Color( 0.25f, 0.85f, 1.0f ) * (2.6f * pulse);
		}
		else if ( _phase == WallPhase.Destroying && _phaseTime >= 0.7f )
		{
			GameObject.Destroy();
		}
	}

	protected override void OnDestroy()
	{
		DestroyEnergyBarrier();
		_anim?.Dispose();
		_anim = null;
	}

	public void DamageUpperShield( float damage, Vector3 hitPos )
	{
		if ( !IsUpperShieldActive ) return;
		UpperShieldHp -= damage;
		_flashAlpha = 1f;
		ApexEffects.SpawnImpact( Scene, hitPos, WorldRotation.Forward, ApexAmmoTheme.Energy );
		if ( UpperShieldHp <= 0f )
		{
			UpperShieldHp = 0f;
			_phase = WallPhase.ShieldBroken;
			DestroyEnergyBarrier();
			if ( _light.IsValid() ) _light.Enabled = false;
			_anim?.Play( "prop_rampart_wall_extended_damage_idle" );
			ApexEffects.SpawnShieldCrack( Scene, hitPos, new Color( 1.0f, 0.45f, 0.12f ) );
			ApexMilesPlayer.PlayAt( "JumpPad_Explo", hitPos, 0.65f );
		}
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( _phase == WallPhase.Destroying ) return;
		// While building, wall only has 120 HP so enemies can shoot it down before it deploys!
		BaseHp -= _phase == WallPhase.Building ? damage.Damage * 3.3f : damage.Damage;
		if ( BaseHp <= 0f )
		{
			_phase = WallPhase.Destroying;
			_phaseTime = 0;
			DestroyEnergyBarrier();
			if ( _light.IsValid() ) _light.Enabled = false;
			_anim?.Play( "prop_rampart_wall_destroy", restart: true );
			ApexEffects.SpawnExplosion( Scene, WorldPosition + Vector3.Up * 32f, new Color( 1f, 0.48f, 0.14f ), 130f, 0.35f );
			ApexMilesPlayer.PlayAt( "JumpPad_Explo", WorldPosition, 0.85f );
		}
	}

	bool IPressable.CanPress( IPressable.Event e ) => _phase != WallPhase.Destroying;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Pack Up Amped Cover", "construction", null );
	bool IPressable.Press( IPressable.Event e )
	{
		ApexMilesPlayer.PlayAt( "UI_InGame_Inventory_Select", WorldPosition, 0.7f );
		GameObject.Destroy();
		return true;
	}

	/// <summary>
	/// Evaluates a bullet ray against all active Rampart Amped Cover barriers in the scene:
	/// - Shots passing from behind (-Forward -> +Forward) are AMPED (+20% damage) and flash the cyan barrier.
	/// - Shots entering from in front (+Forward -> -Forward) are BLOCKED at the barrier plane and damage its 175 HP shield!
	/// </summary>
	public static void ProcessShot( Scene scene, Vector3 origin, Vector3 endPos, float baseDamage,
		out bool blocked, out Vector3 blockPoint, out Vector3 blockNormal, out bool amped )
	{
		blocked = false;
		blockPoint = endPos;
		blockNormal = Vector3.Up;
		amped = false;
		if ( !scene.IsValid() ) return;

		var ray = endPos - origin;
		var rayLen = ray.Length;
		if ( rayLen < 1f ) return;
		var rayDir = ray / rayLen;
		var closestBlockT = rayLen;
		ApexAmpedCover blockingWall = null;

		foreach ( var wall in scene.GetAllComponents<ApexAmpedCover>() )
		{
			if ( !wall.IsValid() || !wall.IsUpperShieldActive ) continue;
			var localOrigin = wall.WorldTransform.PointToLocal( origin );
			var localDir = wall.WorldTransform.NormalToLocal( rayDir );
			if ( MathF.Abs( localDir.x ) < 1e-4f ) continue;

			var t = -localOrigin.x / localDir.x;
			if ( t <= 2f || t >= closestBlockT ) continue;

			var hitLocal = localOrigin + localDir * t;
			if ( MathF.Abs( hitLocal.y ) > BarrierHalfWidth || hitLocal.z < BarrierMinZ || hitLocal.z > BarrierMaxZ )
				continue;

			if ( localDir.x < 0f )
			{
				// Incoming enemy fire from the orange front side -> BLOCKED!
				closestBlockT = t;
				blockingWall = wall;
				blockPoint = origin + rayDir * t;
				blockNormal = wall.WorldRotation.Forward;
			}
			else
			{
				// Outgoing friendly fire from the cyan back side -> AMPED +20%!
				amped = true;
				wall._flashAlpha = 0.85f;
			}
		}

		if ( blockingWall is not null )
		{
			blocked = true;
			amped = false;
			blockingWall.DamageUpperShield( baseDamage, blockPoint );
		}
	}
}
