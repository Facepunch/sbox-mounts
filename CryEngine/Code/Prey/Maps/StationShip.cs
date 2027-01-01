using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;

namespace Prey.Maps;

/// <summary>
/// Talos I on whatever map there is. What's spawned is the hologram table from its bridge. Whoever spawned it sees the whole station as a
/// hologram first and puts that where they want it, and then it's there: from the outside in the sky of the map, and all of it inside for
/// anyone who boards it at the table or gets to one of its airlocks. The host says where it is, and each machine has the station for itself.
/// There's one at a time. It all goes when the table does.
/// </summary>
[Title( "Talos I" ), Category( "Prey" ), Icon( "rocket_launch" )]
public sealed class StationShip : Component, Component.IPressable
{
	/// <summary>Where the middle of the station is, and which way it's turned.</summary>
	[Property, Sync( SyncFlags.FromHost )] public Vector3 Spot { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float Yaw { get; set; }

	/// <summary>How often it's been put somewhere. Until then it's nowhere.</summary>
	[Property, Sync( SyncFlags.FromHost )] public int Version { get; set; }

	/// <summary>Who's about to put it somewhere, and where they have it so far.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Mover { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 AskedSpot { get; private set; }
	[Sync( SyncFlags.FromHost )] public float AskedYaw { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Asked { get; private set; }

	/// <summary>Whose it is.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Owner { get; private set; }

	/// <summary>Which of them the host has everything of, so that there's something to stand on for whoever leads the creatures there.</summary>
	[Sync( SyncFlags.FromHost )] int HostHas { get; set; }

	/// <summary>There's somebody else's already. It can only be put somewhere once that's gone.</summary>
	[Sync( SyncFlags.FromHost )] bool Spare { get; set; }

	/// <summary>How large it is above the table, and how high up its middle is.</summary>
	const float Small = 1f / 420, SmallHeight = 74;

	StationPack pack;
	StationPlacer placer;
	SceneObject small, large, dark, way;
	SceneDirectionalLight[] suns = Array.Empty<SceneDirectionalLight>();
	Vector3 shownSpot;
	float shownYaw, goneSince = -1;
	readonly List<GameObject> areas = new();
	readonly List<string> keys = new();
	Transform there;
	int built;
	bool builtInside, building, elsewhere;
	string shut;

	static StationShip Other( StationShip than ) => than.Scene.GetAllComponents<StationShip>().FirstOrDefault( x => x != than && x.IsValid() && !x.GameObject.IsDestroyed && !x.Spare );

	internal StationPack Pack => pack;
	internal Transform Place => new( Spot, Rotation.FromYaw( Yaw ) );

	/// <summary>Whether all of it is there on this machine, inside and out.</summary>
	internal bool Whole => built == Version && Version > 0 && builtInside && !building;
	internal int Built => built;
	internal IReadOnlyList<GameObject> Areas => areas;

	StationWorld AreaOf( string id ) => areas.Where( x => x.IsValid() ).Select( x => x.GetComponent<StationWorld>() ).FirstOrDefault( x => x.IsValid() && x.Level?.Area.Id == id );

	// ---- The host's part of it

	protected override void OnStart()
	{
		elsewhere = StationWorld.IsMap( Scene );
		if ( !Networking.IsHost || IsProxy || GameObject.IsDestroyed )
			return;
		Owner = Spawner()?.Id ?? Connection.Local.Id;
		// Theirs takes the place of the one that they've had, and the host's of anyone's
		if ( Other( this ) is { } other )
		{
			if ( other.MayMove( Connection.Find( Owner ) ) )
				other.GameObject.Destroy();
			else
				Spare = true;
		}
		if ( Version == 0 && !elsewhere && !Spare )
			Mover = Owner;
	}

	/// <summary>The sandbox notes who has spawned something. Elsewhere it's whoever is nearest.</summary>
	Connection Spawner()
	{
		foreach ( var its in Components.GetAll( FindMode.EverythingInSelf ).Where( x => x.GetType().Name == "Ownable" ) )
		{
			if ( TypeLibrary.GetType( its.GetType() )?.GetProperty( "Owner" )?.GetValue( its ) is Connection owner )
				return owner;
		}
		return Scene.GetAllComponents<PlayerController>().MinBy( x => x.WorldPosition.Distance( WorldPosition ) )?.Network.Owner;
	}

	bool MayMove( Connection who ) => who is not null && (who.Id == Owner || who.IsHost || Connection.Find( Owner ) is null);

	[Rpc.Host( NetFlags.Unreliable )]
	internal void Ask( Vector3 spot, float yaw )
	{
		if ( Rpc.CallerId == Mover && spot.IsFinite )
			(AskedSpot, AskedYaw, Asked) = (spot, yaw, true);
	}

	[Rpc.Host]
	internal void Settle( Vector3 spot, float yaw )
	{
		if ( Rpc.CallerId != Mover || !spot.IsFinite )
			return;
		(Spot, Yaw, AskedSpot, AskedYaw) = (spot, yaw, spot, yaw);
		Version++;
		(Mover, Asked) = (default, false);
	}

	/// <summary>They'd rather not. One that has never been anywhere is gone then.</summary>
	[Rpc.Host]
	internal void GiveUp()
	{
		if ( Rpc.CallerId == Mover )
			NobodyMoves();
	}

	void NobodyMoves()
	{
		(Mover, Asked) = (default, false);
		if ( Version == 0 )
			DestroyGameObject();
	}

	[Rpc.Host]
	void AskToMove()
	{
		// The host doesn't have to wait for somebody who can't decide
		if ( Mover != default && (!Rpc.Caller.IsHost || Mover == Rpc.CallerId) || elsewhere || Spare || !MayMove( Rpc.Caller ) )
			return;
		if ( Version > 0 )
			(AskedSpot, AskedYaw, Asked) = (Spot, Yaw, true);
		Mover = Rpc.CallerId;
	}

	// ---- What everyone has of it

	protected override void OnUpdate()
	{
		if ( !building )
			StationWorld.Watch();
		if ( Networking.IsHost && !IsProxy && Mover != default && Mover != Connection.Local.Id && Connection.Find( Mover ) is null )
		{
			NobodyMoves();
			return;
		}
		if ( Networking.IsHost && !IsProxy && Spare && Other( this ) is null )
			Spare = false;
		if ( PreyGameMount.Current is not { } host || elsewhere )
			return;
		pack ??= host.Talos;
		pack.Load();
		if ( !building && Version > 0 && pack.Outside is not null && (built != Version || !builtInside && pack.Ready) )
			_ = Build();
		if ( Networking.IsHost && !IsProxy && CanStart && HostHas != Version )
			HostHas = Version;
		if ( Application.IsHeadless )
			return;
		if ( Mover == Connection.Local.Id && !placer.IsValid() )
			placer = StationPlacer.Begin( this );
		else if ( Mover != Connection.Local.Id && placer.IsValid() )
			placer.End();
		ShowHolograms();
		Surround();
		AskKey();
	}

	void ShowHolograms()
	{
		if ( pack.Shape is not { } shape )
			return;
		small ??= Hologram( shape );
		void Above( SceneObject its, Transform table )
		{
			its.Transform = new Transform( table.Position + table.Rotation.Up * SmallHeight * table.Scale.x, table.Rotation * Rotation.FromYaw( Time.Now * 9 % 360 ), Small * table.Scale.x );
			its.Attributes.Set( "Shine", new Vector3( 0.16f, 0.72f, 1 ) * 0.8f );
		}
		Above( small, WorldTransform );
		if ( exit.IsValid() )
			Above( way ??= Hologram( shape ), exit.WorldTransform );

		// Where it's about to be. Once it's there, the hologram goes from the bottom up
		bool wanted = Mover != default && (Asked || placer.IsValid());
		if ( wanted )
		{
			var (spot, yaw) = placer.IsValid() ? (placer.Spot, placer.Yaw) : (AskedSpot, AskedYaw);
			if ( large is null || goneSince >= 0 )
				(shownSpot, shownYaw, goneSince) = (spot, yaw, -1);
			float follows = placer.IsValid() ? 1 : 1 - MathF.Exp( -Time.Delta * 9 );
			(shownSpot, shownYaw) = (Vector3.Lerp( shownSpot, spot, follows ), shownYaw + MathX.DeltaDegrees( shownYaw, yaw ) * follows);
			large ??= Hologram( shape );
			large.Attributes.Set( "Gone", -1e6f );
			large.Transform = new Transform( shownSpot, Rotation.FromYaw( shownYaw ) );
		}
		else if ( large is not null )
		{
			// It has been put there, or somebody has thought better of it
			bool put = Version > 0 && Spot.Distance( shownSpot ) < 500;
			if ( put )
				large.Transform = Place;
			if ( goneSince < 0 && (!put || built == Version) )
				goneSince = Time.Now;
			float part = goneSince < 0 ? 0 : (Time.Now - goneSince) / (put ? 3.5f : 0.7f);
			if ( part >= 1 )
			{
				large.Delete();
				(large, goneSince) = (null, -1);
				return;
			}
			large.Attributes.Set( "Gone", MathX.Lerp( pack.Size.Mins.z, pack.Size.Maxs.z, part ) + shownSpot.z );
		}
	}

	SceneObject Hologram( Model shape )
	{
		var its = new SceneObject( Scene.SceneWorld, shape, Place );
		its.Flags.CastShadows = false;
		its.Attributes.Set( "Gone", -1e6f );
		its.Attributes.Set( "Shine", new Vector3( 0.16f, 0.72f, 1 ) );
		return its;
	}

	// ---- The station itself

	/// <summary>Has it where it's wanted, with those who are in it brought along.</summary>
	async Task Build()
	{
		building = true;
		try
		{
			int version = Version;
			bool inside = pack.Ready;
			var place = Place;
			var from = there;
			bool moves = built > 0 && built != version;
			var wanted = inside ? pack.Areas : new[] { pack.Outside };
			var plans = new List<StationLevel>();
			foreach ( var task in wanted.Select( x => GameTask.RunInThreadAsync( () => x.At( place ) ) ).ToArray() )
				plans.Add( await task );
			await GameTask.MainThread();
			if ( !IsValid || !Active || version != Version )
				return;

			// Everyone and everything in there comes along, each on the machine that says where they are
			var along = built > 0 ? Passengers().Select( x => (Who: x.Who, x.Area, At: from.ToLocal( x.Who.WorldTransform.WithScale( 1 ) )) ).ToArray() : Array.Empty<(GameObject Who, string Area, Transform At)>();
			var (old, oldKeys) = (areas.ToArray(), keys.ToArray());
			areas.Clear();
			keys.Clear();
			there = place;
			var first = along.Select( x => x.Area ).Append( StationArea.Exterior ).ToHashSet();
			var start = plans.FirstOrDefault( x => x.Area.Id == "lobby" ) is { } lobby ? new List<Vector3> { StartOf( lobby ).Position } : new List<Vector3>();
			foreach ( var plan in plans.Where( x => first.Contains( x.Area.Id ) ) )
				Add( plan, version, inside, start );
			foreach ( var (who, area, at) in along )
			{
				if ( !who.IsValid() )
					continue;
				if ( !moves )
				{
					// Only what's under them has been made anew
					AreaOf( area )?.MakeSolid( who.WorldPosition, 900, double.MaxValue );
					continue;
				}
				var to = place.ToWorld( at );
				if ( who.GetComponent<PlayerController>() is { IsProxy: false } player && AreaOf( area ) is { } its )
				{
					var eyes = player.EyeAngles;
					its.Bring( who, to.Position + Vector3.Up, eyes.WithYaw( eyes.yaw + place.Rotation.Yaw() - from.Rotation.Yaw() ).ToRotation() );
					continue;
				}
				AreaOf( area )?.MakeSolid( to.Position, 400, double.MaxValue );
				who.WorldTransform = to.WithScale( who.WorldScale );
				who.Transform.ClearInterpolation();
				who.GetComponent<NavMeshAgent>()?.SetAgentPosition( to.Position );
			}
			if ( cameFrom is not null && exit.IsValid() )
				exit.WorldTransform = place.ToWorld( from.ToLocal( exit.WorldTransform ) );
			foreach ( var gone in old )
				gone.Destroy();
			foreach ( var key in oldKeys )
				StationWorld.Registry.Remove( key );
			built = version;

			// The others aren't looked at by anybody yet
			foreach ( var plan in plans.Where( x => !first.Contains( x.Area.Id ) ).OrderBy( x => x.Area.Id == "lobby" ? 0 : 1 ).ToArray() )
			{
				var last = areas.LastOrDefault()?.GetComponent<StationWorld>();
				do
					await Task.Frame();
				while ( last.IsValid() && last.Filling && !Application.IsHeadless );
				if ( !IsValid || !Active || version != Version )
					return;
				Add( plan, version, inside, start );
			}
			builtInside = inside;
		}
		catch ( TaskCanceledException )
		{
			// It's gone
		}
		catch ( Exception e )
		{
			// Not over and over
			(built, builtInside) = (Version, true);
			Log.Warning( $"Prey: couldn't put Talos I there: {e.Message} {e.StackTrace}" );
		}
		finally
		{
			building = false;
		}
	}

	void Add( StationLevel plan, int version, bool inside, List<Vector3> start )
	{
		var key = $"ship|{Id}|{version}|{inside}|{plan.Area.Id}";
		StationWorld.Registry[key] = new StationWorld.Data( plan, start, PreyGameMount.Current, true, false, true ) { At = there };
		keys.Add( key );
		var root = Scene.CreateObject( false );
		root.Name = $"Talos I: {plan.Area.Title}";
		// Hidden, or else cleaning up would take it from under everyone before the table
		root.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		root.NetworkMode = NetworkMode.Never;
		root.AddComponent<StationWorld>().Key = key;
		root.Enabled = true;
		areas.Add( root );
	}

	static StationLevel.Start StartOf( StationLevel lobby )
		=> lobby.Starts.FirstOrDefault( x => x.Name.Equals( lobby.Area.Start, StringComparison.OrdinalIgnoreCase ) ) is { Name: not null } start ? start : lobby.Starts.FirstOrDefault();

	/// <summary>Whoever and whatever is in one of the areas or stands on its outside, and is led by this machine. Whoever sits in something goes with that.</summary>
	IEnumerable<(GameObject Who, string Area)> Passengers()
	{
		var found = Scene.GetAllComponents<PlayerController>().Where( x => !x.IsProxy ).Select( x => x.GameObject.Root )
			.Concat( Scene.GetAll<Sandbox.Npcs.BaseNpc>().Where( x => !x.IsProxy ).Select( x => x.GameObject.Root ) )
			.Concat( Scene.GetAll<Rigidbody>().Where( x => !x.IsProxy && !x.Tags.Has( StationProps.Tag ) ).Select( x => x.GameObject.Root ) ).Distinct().Where( x => !x.IsProxy ).ToArray();
		var outside = AreaOf( StationArea.Exterior );
		foreach ( var who in found )
		{
			if ( StationWorld.Aboard( Scene, who.WorldPosition + Vector3.Up * 30 ) is { } area )
				yield return (who, area.Level.Area.Id);
			else if ( outside.IsValid() && (outside.Level.InAirlock( who.WorldPosition + Vector3.Up * 30 ) || On( who )) )
				yield return (who, StationArea.Exterior);
		}
	}

	/// <summary>Whether they stand on the hull.</summary>
	bool On( GameObject who ) => Scene.Trace.Ray( who.WorldPosition + Vector3.Up * 20, who.WorldPosition + Vector3.Down * 50 ).IgnoreGameObjectHierarchy( who ).WithoutTags( "player", "npc" ).Run() is { Hit: true } hit
		&& hit.GameObject?.Parent is { } on && areas.Contains( on );

	// ---- Coming aboard and leaving

	/// <summary>Where they were when they came aboard, on their own machine.</summary>
	(Vector3 At, Angles Eyes)? cameFrom;
	GameObject exit;

	internal bool CanBoard => CanStart && HostHas == Version;

	/// <summary>Whether the first area that they come to is there on this machine. The others follow while they're in it.</summary>
	bool CanStart => AreaOf( "lobby" ) is { Readying: false } && built == Version;

	/// <summary>Has somebody be in the lobby, on their own machine.</summary>
	internal bool Board( GameObject who )
	{
		if ( who?.GetComponentInChildren<PlayerController>() is not { IsProxy: false } player || !CanBoard || AreaOf( "lobby" ) is not { } lobby )
			return false;
		// Not back onto the hull, which may be somewhere else by then
		cameFrom = On( who ) || StationWorld.Aboard( Scene, who.WorldPosition + Vector3.Up * 30 ) is not null ? null : (who.WorldPosition, player.EyeAngles);
		var start = StartOf( lobby.Level );
		lobby.Bring( who, start.Position + Vector3.Up * 4, Rotation.FromYaw( start.Yaw ) );
		var room = Room( who, start.Position );
		// Where the station has been put into the ground, that may be a little higher than its floor
		for ( int up = 4; up <= 160; up += 6 )
		{
			var at = room + Vector3.Up * up;
			if ( Scene.Trace.Box( new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) ), at, at ).IgnoreDynamic().WithoutTags( "player" ).Run().StartedSolid )
				continue;
			who.WorldPosition = at;
			break;
		}
		PutExit( lobby, start );
		TyphonSpot.Leave( Scene, who.WorldPosition, new[] { "Play_UI_Inventory_Stacks_Confirm" } );
		return true;
	}

	/// <summary>Not where somebody else who has just come is still standing, but beside them.</summary>
	Vector3 Room( GameObject who, Vector3 at )
	{
		var others = Scene.GetAllComponents<PlayerController>().Where( x => x.GameObject.Root != who ).Select( x => x.WorldPosition ).ToArray();
		foreach ( float away in new[] { 0f, 50, 90 } )
		{
			for ( int i = 0; i < (away > 0 ? 8 : 1); i++ )
			{
				var to = at + Rotation.FromYaw( i * 45 ).Forward * away;
				if ( others.Any( x => x.Distance( to ) < 40 ) )
					continue;
				if ( away == 0 )
					return to;
				var (high, box) = (Vector3.Up * 24, new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 48 ) ));
				if ( Scene.Trace.Box( box, at + high, to + high ).IgnoreDynamic().WithoutTags( "player" ).Run().Hit )
					continue;
				var floor = Scene.Trace.Ray( to + high, to - high ).IgnoreDynamic().WithoutTags( "player" ).Run();
				if ( floor.Hit )
					return floor.HitPosition;
			}
		}
		return at;
	}

	/// <summary>Has them be back where they came from.</summary>
	internal bool Leave( GameObject who )
	{
		if ( who?.GetComponentInChildren<PlayerController>() is not { IsProxy: false } || AreaOf( StationArea.Exterior ) is not { } outside )
			return false;
		var (at, eyes) = cameFrom ?? (Beside(), new Angles( 0, WorldRotation.Yaw(), 0 ));
		outside.Bring( who, at + Vector3.Up * 2, eyes.ToRotation() );
		return true;
	}

	/// <summary>Somewhere to stand by the table.</summary>
	Vector3 Beside()
	{
		foreach ( int yaw in new[] { 0, 180, 90, 270, 45, 225 } )
		{
			var at = WorldPosition + Rotation.FromYaw( WorldRotation.Yaw() + yaw ).Forward * 90;
			var fits = Scene.Trace.Box( new BBox( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 72 ) ), at + Vector3.Up * 30, at + Vector3.Down * 40 ).IgnoreDynamic().WithoutTags( "player" ).Run();
			if ( fits.Hit && !fits.StartedSolid )
				return fits.EndPosition;
		}
		return WorldPosition + Vector3.Up * 60;
	}

	/// <summary>A table like the one outside, near to where they come in, for getting off the station again.</summary>
	void PutExit( StationWorld lobby, StationLevel.Start start )
	{
		if ( exit.IsValid() )
			return;
		var way = Rotation.FromYaw( start.Yaw );
		Vector3? best = null;
		foreach ( int side in new[] { 140, -140, 180, 110, -110, 90, -90, 60, -60 } )
		{
			foreach ( float away in new[] { 95f, 130f, 170f } )
			{
				var at = start.Position + way * Rotation.FromYaw( side ).Forward * away;
				var fits = Scene.Trace.Box( new BBox( new Vector3( -30, -30, 0 ), new Vector3( 30, 30, 50 ) ), at + Vector3.Up * 30, at + Vector3.Down * 30 ).IgnoreDynamic().WithoutTags( "player" ).Run();
				if ( best is null && fits.Hit && !fits.StartedSolid && MathF.Abs( fits.EndPosition.z - start.Position.z ) < 24 && !Scene.Trace.Ray( start.Position + Vector3.Up * 40, at + Vector3.Up * 40 ).IgnoreDynamic().WithoutTags( "player" ).Run().Hit )
					best = fits.EndPosition;
			}
		}
		exit = Scene.CreateObject( false );
		exit.Name = "Leave Talos I";
		exit.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;
		exit.NetworkMode = NetworkMode.Never;
		exit.WorldTransform = new Transform( best ?? start.Position + way.Backward * 60, way, 0.42f );
		exit.AddComponent<StationExit>().Ship = this;
		exit.Enabled = true;
	}

	bool IPressable.CanPress( IPressable.Event e ) => !elsewhere && Mover == default;
	bool IPressable.Press( IPressable.Event e ) => e.Source.IsValid() && Mover == default && Board( e.Source.GameObject.Root );

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( elsewhere )
			return new IPressable.Tooltip( "You're on Talos I", "rocket_launch", "There can't be another one here", false );
		if ( pack?.Failed is not null )
			return new IPressable.Tooltip( "Talos I can't be loaded", "error", pack.Failed, false );
		if ( Spare )
			return new IPressable.Tooltip( "Talos I", "rocket_launch", "Somebody else's is here already", false );
		if ( Version == 0 && Mover == default )
			return new IPressable.Tooltip( "Talos I", "rocket_launch", MayMove( Connection.Local ) ? "R: choose where it goes" : "It isn't anywhere yet", false );
		if ( Mover != default )
			return new IPressable.Tooltip( "Talos I", "rocket_launch", $"{Connection.Find( Mover )?.DisplayName ?? "Somebody"} is choosing where it goes", false );
		if ( !CanBoard )
			return new IPressable.Tooltip( "Talos I", "hourglass_top", Loading, false );
		return new IPressable.Tooltip( "Board Talos I", "rocket_launch", MayMove( Connection.Local ) ? "R: move the station" : "" );
	}

	internal string Loading => pack is null ? "" : pack.Ready ? "Coming together" : $"Loading, {pack.Done * 100:0}%";

	/// <summary>The other thing to do at the table.</summary>
	void AskKey()
	{
		if ( Mover != default && !Networking.IsHost || Mover == Connection.Local.Id || Spare || !Input.Pressed( "Reload" ) || !MayMove( Connection.Local ) )
			return;
		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );
		if ( !player.IsValid() || player.EyeTransform.Position.Distance( WorldPosition ) > 260 || !player.UseInputControls )
			return;
		var eyes = player.EyeTransform;
		var hit = Scene.Trace.Ray( eyes.Position, eyes.Position + player.EyeAngles.Forward * 200 ).IgnoreGameObjectHierarchy( player.GameObject.Root ).Run();
		if ( hit.GameObject.IsValid() && (hit.GameObject == GameObject || GameObject.IsAncestor( hit.GameObject )) )
			AskToMove();
	}

	// ---- The map around it

	/// <summary>
	/// The map stays to be seen from the station's windows. What it has in its air isn't in here though, and neither is its sun, as there
	/// are gaps between the walls where the game has none to shine in. Areas without a window have black all around for the same reason.
	/// All of this is only so for whoever's in here, so the map's own components are left as they are.
	/// </summary>
	void Surround()
	{
		var its = StationWorld.Looking( Scene );
		string id = its.IsValid() && areas.Contains( its.GameObject ) && its.Level.Area.Id != StationArea.Exterior ? its.Level.Area.Id : null;
		if ( id != shut )
		{
			shut = id;
			dark?.Delete();
			dark = null;
			Shine();
			if ( id is null )
				return;
			suns = Scene.SceneWorld.SceneObjects.OfType<SceneDirectionalLight>().Where( x => x.RenderingEnabled ).ToArray();
			var outlines = its.Level.Rooms.Where( x => x.Outline.Length > 2 ).ToArray();
			if ( outlines.Length == 0 )
				return;
			var bounds = BBox.FromPoints( outlines.SelectMany( x => x.Outline.SelectMany( y => new[] { new Vector3( y, x.Low ), new Vector3( y, x.High ) } ) ) ).Grow( 400 );
			if ( its.Level.Area.Closed )
			{
				dark = new SceneObject( Scene.SceneWorld, Night(), new Transform( bounds.Center, Rotation.Identity, bounds.Size ) );
				dark.Flags.CastShadows = false;
			}
		}
	}

	/// <summary>The map has its sun again.</summary>
	void Shine()
	{
		foreach ( var sun in suns )
		{
			if ( sun.IsValid() )
				sun.RenderingEnabled = true;
		}
		suns = Array.Empty<SceneDirectionalLight>();
	}

	static Model night;

	/// <summary>A box that's black from the inside, one unit large.</summary>
	static Model Night()
	{
		if ( night is { IsError: false } )
			return night;
		var vertices = new List<StationModels.Vertex>();
		var indices = new List<int>();
		foreach ( var way in new[] { Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down } )
		{
			var turn = Rotation.LookAt( way, MathF.Abs( way.z ) > 0.5f ? Vector3.Forward : Vector3.Up );
			int at = vertices.Count;
			foreach ( var (y, z) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) } )
				vertices.Add( new StationModels.Vertex { Position = (way + turn.Left * y + turn.Up * z) * 0.5f, Normal = -way, Tangent = new Vector4( turn.Left, 1 ), Color = new Color32( 255, 255, 255, 255 ) } );
			// Whichever way round, one of them is to be seen from within
			foreach ( int i in new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 } )
				indices.Add( at + i );
		}
		var mesh = new Mesh( Material.Load( "materials/dev/black_unlit_no_fog.vmat" ), MeshPrimitiveType.Triangles );
		mesh.CreateVertexBuffer( vertices.Count, vertices.ToArray().AsSpan() );
		mesh.CreateIndexBuffer( indices.Count, indices.ToArray().AsSpan() );
		mesh.Bounds = BBox.FromPositionAndSize( Vector3.Zero, 1 );
		return night = Model.Builder.WithName( $"mount://{PreyGameMount.Id}/station/night.vmdl" ).AddMesh( mesh ).Create();
	}

	protected override void OnPreRender()
	{
		if ( shut is null )
			return;
		// The map sets it anew every frame
		Scene.SceneWorld.GradientFog.Enabled = false;
		foreach ( var sun in suns )
		{
			if ( sun.IsValid() )
				sun.RenderingEnabled = false;
		}
	}

	protected override void OnDisabled()
	{
		if ( placer.IsValid() )
			placer.End();
		placer = null;
		if ( built > 0 && !Scene.IsLoading )
			PutOut();
		Shine();
		foreach ( var its in new[] { small, large, dark, way } )
			its?.Delete();
		(small, large, dark, way, shut) = (null, null, null, null, null);
		foreach ( var area in areas.Where( x => x.IsValid() ) )
			area.Destroy();
		areas.Clear();
		foreach ( var key in keys )
			StationWorld.Registry.Remove( key );
		keys.Clear();
		StationMemory.Forget();
		if ( exit.IsValid() )
			exit.Destroy();
		(exit, cameFrom, built, builtInside) = (null, null, 0, false);
	}

	/// <summary>Nobody's left in the sky when it goes.</summary>
	void PutOut()
	{
		int n = 0;
		foreach ( var (who, _) in Passengers().ToArray() )
		{
			if ( who.GetComponent<PlayerController>() is { } player )
			{
				var (at, eyes) = cameFrom ?? (Beside(), player.EyeAngles);
				who.WorldPosition = at + Vector3.Up * 2;
				player.EyeAngles = eyes;
				if ( player.Body.IsValid() )
					player.Body.Velocity = 0;
			}
			else
			{
				// They stand around where the table was, and things are in a ring outside of that
				bool npc = who.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid();
				var at = WorldPosition + Rotation.FromYaw( n * 137.5f ).Forward * ((npc ? 140 : 260) + 9 * n);
				n++;
				var down = Scene.Trace.Ray( at + Vector3.Up * 100, at + Vector3.Down * 1000 ).IgnoreDynamic().Run();
				who.WorldPosition = (down.Hit && !down.StartedSolid ? down.HitPosition : WorldPosition) + Vector3.Up * 12;
				who.GetComponent<NavMeshAgent>()?.SetAgentPosition( who.WorldPosition );
			}
			who.Transform.ClearInterpolation();
		}
	}
}

/// <summary>The table that somebody gets off the station at.</summary>
[Title( "Leave Talos I" ), Category( "Prey" ), Icon( "logout" ), Hide]
public sealed class StationExit : Component, Component.IPressable
{
	internal StationShip Ship;

	protected override void OnEnabled()
	{
		if ( Components.Get<ModelRenderer>( FindMode.EverythingInSelf ) is not null )
			return;
		_ = Dress();
	}

	async Task Dress()
	{
		var model = await Model.LoadAsync( StationTable.Uri );
		if ( !IsValid )
			return;
		AddComponent<ModelRenderer>().Model = model;
		var shape = AddComponent<ModelCollider>();
		(shape.Model, shape.Static) = (model, true);
	}

	bool IPressable.CanPress( IPressable.Event e ) => Ship.IsValid();
	bool IPressable.Press( IPressable.Event e ) => Ship.IsValid() && e.Source.IsValid() && Ship.Leave( e.Source.GameObject.Root );
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( "Leave Talos I", "logout", "Back to where you came from" );
}

/// <summary>The hologram table of the station's bridge.</summary>
internal sealed class StationTable : ResourceLoader<PreyGameMount>
{
	const string File = "objects/user/jfuhrer/bridge_set/bridge_table_hologram.cgf";
	public static string Uri => $"mount://{PreyGameMount.Id}/station/table.vmdl";

	public static bool IsThere( PreyGameMount host ) => host.Files.Exists( File ) && StationPack.IsThere( host );

	protected override async Task<object> LoadAsync()
	{
		var station = Host.Station;
		var key = new ModelKey( File, null );
		if ( ThreadSafe.IsMainThread )
			station.Prepare( key, null );
		else
		{
			await GameTask.RunInThreadAsync( () =>
			{
				station.Prepare( key, null );
				return true;
			} );
			await GameTask.MainThread();
		}
		return station.Get( key );
	}
}

/// <summary>The station for the spawn menu.</summary>
internal sealed class StationPrefab : ResourceLoader<PreyGameMount>
{
	public StationPrefab() => Tags.Add( "item" );

	protected override object Load()
	{
		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", "Talos I" )
			.WithMetadata( "Group", "Talos I" )
			.WithMetadata( "PreviewModel", StationTable.Uri );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			// Other mods' scene systems may have put something of their own in here first, which would become the prefab
			foreach ( var stray in Game.ActiveScene.Children.ToArray() )
				stray.DestroyImmediate();

			var root = new GameObject( false, "Talos I" ) { NetworkMode = NetworkMode.Object, WorldScale = 0.62f };
			root.Tags.Add( "removable", "prey_station" );
			var model = Model.Load( StationTable.Uri );
			root.AddComponent<ModelRenderer>().Model = model;
			var shape = root.AddComponent<ModelCollider>();
			(shape.Model, shape.Static) = (model, true);
			root.AddComponent<StationShip>();
			root.Enabled = true;
		}

		return builder.Create();
	}
}
