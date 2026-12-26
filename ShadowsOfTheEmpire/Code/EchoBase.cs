using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class EchoBase( int segment, bool combat = false, bool campaign = false ) : FootScene
{
	protected override Texture GetThumbnail() => Host.MissionArt( segment );

	const float Scale = PcMeshes.Scale;
	bool Gall => segment is 14 or 15;
	public override string Title => segment switch
	{
		4 => "Escape from Echo Base A",
		5 => "Escape from Echo Base B",
		14 => "6a. Gall Spaceport A",
		15 => "6b. Gall Spaceport B",
		_ => throw new ArgumentOutOfRangeException()
	};

	// The scene serializer retains resource paths. Keep the actual resources
	// alive for that scene only. No decoded PE buffers escape BuildScene.
	readonly List<Resource> resources = new();
	// Separate combat and opt-in campaign owners for Echo and Gall. Owner check
	// prevents a retired loader from invalidating a newer mount.
	static readonly EchoBase[] owners = new EchoBase[6];
	static int OwnerSlot( int level, bool isCampaign ) => level switch
	{
		14 => isCampaign ? 5 : 3,
		15 => 4,
		_ => isCampaign ? 2 : level - 4
	};
	int Slot => OwnerSlot( segment, campaign );
	static EchoBase Owner( int level, bool isCampaign ) =>
		level is 4 or 5 or 14 or 15 ? owners[OwnerSlot( level, isCampaign )] : null;
	LevelData.Control[] controls;
	LevelData.Walker walker;
	LevelData.Departure departure;
	EchoMessages messages;
	internal static EchoMessages Messages => owners[1]?.messages;
	internal static LevelData.Departure DepartureFor( bool campaign ) => Owner( 4, campaign )?.departure;
	LevelData.Patrol[] patrols;
	internal static LevelData.Patrol Patrol( int level, bool campaign, int index ) =>
		Owner( level, campaign )?.patrols is {} records && (uint)index < records.Length ? records[index] : null;
	LevelData.Flyby flight;
	internal static LevelData.Flyby Flight => owners[4]?.flight;
	readonly LevelData.GallActor[] bosses = new LevelData.GallActor[2];
	internal static LevelData.GallActor GallBoss( bool ship ) => owners[4]?.bosses[ship ? 1 : 0];
	readonly LevelData.Tripod[] guns = new LevelData.Tripod[2];
	internal static LevelData.Tripod Gun( bool retracting, bool campaign ) => Owner( 14, campaign )?.guns[retracting ? 1 : 0];
	internal static LevelData.FogMap Fog( int level, bool campaign ) =>
		Owner( level, campaign )?.Profiles;
	internal static LevelData.Walker WalkerData => owners[1]?.walker;
	internal static LevelData.Walker MapWalker( int level ) => Owner( level, false )?.walker;
	internal static LevelData.Control[] Logic( int level, bool campaign ) =>
		Owner( level, campaign )?.controls;
	readonly LevelData.Rig[] rigs = new LevelData.Rig[2];
	internal static LevelData.Rig Lookup( int level, bool beast, bool campaign ) =>
		Owner( level, campaign )?.rigs[beast ? 1 : 0];

	protected override void ReleaseLevel()
	{
		if ( owners[Slot] == this ) owners[Slot] = null;
		controls = null;
		walker = null;
		departure = null;
		messages = null;
		patrols = null;
		flight = null;
		Array.Clear( rigs );
		Array.Clear( guns );
		Array.Clear( bosses );
		resources.Clear();
	}

	protected override void BuildLevel()
	{
		using var source = Host.OpenData( $"DATA{segment:D2}.DLL" );
		var level = LevelData.Read( source );
		var regions = level.ReadRegions();
		using var executable = Host.OpenData( "Shadows.exe" );
		var bank = new PcPictures( executable );
		string name = Gall ? $"sote/gall{segment}" + (campaign ? "_campaign" : "_combat") : $"sote/echo{segment}" + (campaign ? "_campaign" : combat ? "_combat" : "");
		var meshes = new PcMeshes( level, bank, name, resources );
		Model BuildModel( string modelName, HashSet<int> records ) => meshes.BuildModel( modelName,
			records.Select( id => new LevelData.Part( id, LevelData.Basis.Identity ) ) );

		if ( combat ) controls = level.Controls( regions, Gall );
		// These single-floor regions have a walkable cap that travels with
		// the model. Other regions can contain independent terrain too.
		HashSet<int> moving = segment switch
		{
			14 => [6, 7, 8, 13],
			15 => [4, 28],
			_ => null
		};
		var world = BuildWorld( segment, level, regions, meshes, resources, name,
			scriptedFloors: combat, movingFloors: moving, gallB: segment == 15, panels: Gall ? null : controls );

		if ( segment == 4 )
		{
			var models = new Dictionary<int, Model>();
			foreach ( var (root, shared, yaw) in level.HangarProps() )
			{
				if ( !models.TryGetValue( shared, out var prop ) )
					models[shared] = prop = BuildModel( $"{name}/prop{shared}", level.ModelGeometry( root ) );
				var obj = new GameObject( true, "Hangar speeder" ) { Parent = world };
				obj.LocalPosition = root.Placement * Scale;
				obj.LocalRotation = Rotation.FromYaw( yaw );
				obj.AddComponent<ModelRenderer>().Model = prop;
			}
		}

		if ( combat )
		{
			var encounter = new GameObject( true, Title ).AddComponent<EchoEncounter>();
			// MapInstance discards client-side Snapshot roots on an in-place swap.
			// Both peers build authored surfaces locally. Only the host spawns actors.
			world.NetworkMode = encounter.GameObject.NetworkMode = NetworkMode.Never;
			static GameObject ActorRoot( string title ) => new( true, title ) { NetworkMode = NetworkMode.Object };
			encounter.Level = segment;
			encounter.Campaign = campaign;
			encounter.PanelWorld = world;
			if ( segment == 5 ) messages = new EchoMessages( executable );
			if ( segment == 4 )
			{
				departure = level.ReadDeparture( bank, meshes, name );
				var ship = new GameObject( true, "Echo hangar Falcon" ) { Parent = world };
				ship.AddComponent<ModelRenderer>().Model = departure.Hull;
				departure.Pose( ship, departure.Initial );
				encounter.Falcon = ship;
			}
			if ( Gall )
			{
				encounter.GameObject.AddComponent<GallMusic>();
				encounter.Messages = encounter.GameObject.AddComponent<GallMessages>();
				encounter.Messages.Encounter = encounter;
			}
			var collision = new PcCollision( level, Scale );
			foreach ( var spec in controls )
			{
				if ( spec == null ) continue;
				var region = spec.RegionId >= 0 ? regions[spec.RegionId] : null;
				bool panel = spec.Kind is 7 or 8;
				var obj = new GameObject( true, $"Echo control {spec.Index}" ) { Parent = world };
				var control = obj.AddComponent<EchoControl>();
				control.Encounter = encounter;
				control.Index = spec.Index;
				if ( spec.Panel is { Record: >= 0 } surface )
				{
					var part = new LevelData.Part( surface.Record, LevelData.Basis.Identity );
					obj.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"{name}/switch{spec.Index}", [part] );
					surface.ActiveMaterial = meshes.SwitchMaterial( surface.Record, surface.ActivePicture );
				}
				if ( spec.Kind == 11 )
				{
					control.Screen = world.Children.Select( child => child.GetComponent<GallScreen>() )
						.Single( s => s.IsValid() && s.Region == spec.RegionId );
					continue;
				}
				if ( spec.RegionId < 0 || spec.Kind == 9 || (!panel && !region.Tags.Contains( 14 )) ) continue;
				var at = Vector3.Zero;
				// The class 8 switch shares its visible region with hangar walls.
				// 49E3EC uses tag 18 for its interaction surface.
				var parts = panel ? level.GeometryFor( region, !Gall || spec.Kind == 8 ? 18 : 9 ).Select( id =>
					new LevelData.Part( id, LevelData.Basis.Identity ) ).ToList() : level.MovingParts( region, out at );
				if ( parts.Count == 0 ) continue;
				obj.LocalPosition = at * Scale;
				if ( Gall ) obj.Tags.Add( "world" );
				if ( !panel )
				{
					obj.Tags.Add( "sote_pickup_floor" );
					obj.AddComponent<EchoFloor>().Region = spec.RegionId;
				}
				string path = $"{name}/control{spec.Index}";
				foreach ( var part in parts ) collision.AddPart( part );
				// 47C134..16D and 49F11A..15A give both visual groups the
				// same pose and visibility. Collision can use a separate cap.
				var caps = Gall && !panel && region.Tags.Contains( 15 )
					? level.MovingParts( region, out _, 15 ) : null;
				if ( moving?.Contains( spec.RegionId ) == true )
				{
					var local = LevelData.Basis.Identity with { Origin = -at };
					foreach ( int id in level.GeometryFor( region, 1 ) )
						collision.AddPart( new LevelData.Part( id, local ), true );
				}
				else if ( caps != null )
				{
					foreach ( var floor in caps )
						collision.AddPart( floor, true );
				}
				if ( !panel )
				{
					// Exact face matches in the tag 14 list, checked by audit_moving_caps.py.
					if ( caps != null && !(segment == 14 && region.Id is 6 or 7 or 8 or 13)
						&& !(segment == 15 && region.Id == 4) ) parts.AddRange( caps );
					obj.AddComponent<ModelRenderer>().Model = meshes.BuildModel( path, parts );
				}
				var physics = collision.Build( $"{path}.vphys" );
				var hull = obj.AddComponent<PhysicsCollider>( false );
				hull.Static = panel;
				hull.Physics = physics;
				resources.Add( hull.Physics );
				hull.Enabled = true;
			}
			if ( Gall )
			{
				level.GallSwitches( encounter, controls, world, meshes, name );
				patrols = level.GallPatrols( meshes, name );
				for ( int i = 0; i < patrols.Length; i++ )
				{
					var actor = patrols[i];
					var obj = ActorRoot( $"Gall patrol {i}" );
					obj.Tags.Add( "npc" );
					obj.Tags.Add( "imperial" );
					obj.LocalPosition = actor.Start * Scale;
					obj.LocalRotation = Rotation.FromYaw( actor.Heading );
					var ai = obj.AddComponent<GallPatrol>();
					ai.Encounter = encounter;
					ai.Level = segment;
					ai.Campaign = campaign;
					ai.Index = i;
				}
			}
			if ( segment == 15 )
			{
				flight = level.GallFlight( meshes, name );
				var craft = new GameObject( true, "Gall flyby" ) { Parent = world };
				encounter.Flight = craft.AddComponent<GallFlight>();
				encounter.Flight.Encounter = encounter;
				bosses[0] = level.ReadGallActor( bank, meshes, $"{name}/fett", false, false );
				bosses[1] = level.ReadGallActor( bank, meshes, $"{name}/slave", true, false );
				encounter.Fett = GallBank.Create( false, encounter, bosses[0] );
				encounter.Slave = GallBank.Create( true, encounter, bosses[1] );
				encounter.Fett.GameObject.NetworkMode = encounter.Slave.GameObject.NetworkMode = NetworkMode.Object;
			}
			if ( segment is 5 or 15 )
			{
				walker = level.ReadWalker( regions, meshes, $"{name}/atst", slot: Gall ? 2 : 0 );
				var obj = ActorRoot( Gall ? "Gall AT-ST" : "Echo Base AT-ST" );
				obj.LocalPosition = walker.Start * Scale;
				obj.LocalRotation = Rotation.FromYaw( walker.Heading );
				encounter.Walker = obj.AddComponent<EchoWalker>();
				encounter.Walker.Gall = Gall;
				encounter.Walker.Encounter = encounter;
				// Info 13 shares region 75 with the arena. Only bind the static floor.
				if ( Gall ) encounter.Walker.Arena = world.GetComponentsInChildren<EchoFloor>()
					.Single( f => f.Region == 75 && !f.GetComponent<EchoControl>().IsValid() );
			}
			encounter.Impacts = level.BuildImpacts( meshes, name );
			encounter.Bolt = level.BuildBolt( meshes, $"{name}/bolt" );
			foreach ( var (position, yaw, delay, index, retracting) in level.TripodPlacements() )
			{
				if ( Gall )
					guns[retracting ? 1 : 0] ??= level.ReadTripod( meshes, $"{name}/gun{index}", index );
				var gun = ActorRoot( retracting ? "Retractable cannon" : "Tripod Cannon" );
				gun.Tags.Add( "npc" );
				gun.Tags.Add( "imperial" );
				gun.LocalPosition = position * Scale;
				gun.LocalRotation = Rotation.FromYaw( yaw );
				gun.AddComponent<ModelRenderer>();
				var tripod = gun.AddComponent<EchoTripod>();
				tripod.MapPlaced = true;
				tripod.Level = segment;
				tripod.Campaign = campaign;
				tripod.Retracting = retracting;
				tripod.MapEncounter = encounter;
				tripod.InitialDelay = delay;
			}
			foreach ( var actor in level.ReadTroops() )
			{
				if ( actor.ObjectPosition.z == -2000 ) continue;
				bool beast = level.IsWampa( actor );
				int kind = beast ? 1 : 0;
				rigs[kind] ??= level.BuildRig( actor, bank, meshes, $"{name}/rig{kind}" );
				var npc = ActorRoot( (beast ? "Wampa " : Gall ? "Stormtrooper " : "Snowtrooper ") + actor.Index );
				npc.LocalPosition = actor.Root.Placement * Scale;
				npc.LocalRotation = Rotation.FromYaw( level.ActorValue( actor, 16 ) + 180 );
				var ai = npc.AddComponent<EchoCombat>();
				ai.Encounter = encounter;
				ai.Level = segment;
				ai.Campaign = campaign;
				ai.IdleDelay = level.ActorValue( actor, 124 );
				ai.SightSquared = level.ActorValue( actor, 132 );
				ai.CloseSquared = level.ActorValue( actor, 140 );
				ai.FarSquared = level.ActorValue( actor, 144 );
				ai.Beast = beast;
				// 4A16AA..4A1713. The Jedi section multiplier starts in Gall.
				if ( Gall && !beast )
				{
					ai.BoltDamage = 12;
					ai.SilentHurt = level.SilentHurt( actor );
				}
				ai.ActorIndex = actor.Index;
				ai.DeathRelay = actor.DeathRelay;
				ai.Health = ai.StartHealth = level.ActorValue( actor, 120 );
				ai.AddHull();
			}
			owners[Slot] = this;
		}

		var point = FootWorld.Spawn( level.PlayerStart(), world, Gall ? "Gall start" : "Echo Base start" );
		if ( Gall )
		{
			point.AddComponent<GallArrival>();
			level.JetStation( world, segment );
		}
	}
}

internal sealed partial class LevelData
{
	internal sealed partial record PanelSurface
	{
		// Assigned while staging the bank. Runtime-created materials do not
		// survive scene property serialization by path.
		internal Material ActiveMaterial { get; set; }
	}
}

public sealed partial class EchoControl
{

	partial void SetPanelFrame( bool active )
	{
		if ( GetComponent<ModelRenderer>() is {} renderer )
			renderer.MaterialOverride = active ? Source.Panel.ActiveMaterial : null;
	}
}
