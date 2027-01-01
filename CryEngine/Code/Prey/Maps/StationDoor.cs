using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey.Maps;

/// <summary>
/// One of the station's doors. A player opens it by hand, or only with what's on the wall for that when it has something there.
/// Creatures push it open where they go through.
/// </summary>
[Title( "Talos I Door" ), Category( "Prey" ), Icon( "sensor_door" ), Hide]
public sealed class StationDoor : Component, Component.IPressable
{
	internal DoorSource Source;
	internal Model[] Models;
	internal Vector3 Reach;
	internal bool StartsOpen;

	/// <summary>What it's called.</summary>
	internal string Title = "Door";

	/// <summary>What it sounds like, by the game's names for that.</summary>
	internal Prey.Formats.MissionFile.Heard Sounds;

	/// <summary>How long it's open for, in seconds, or less than nothing when that's until somebody shuts it.</summary>
	internal float Stays;

	/// <summary>What it's opened with from ahead of it and from behind it, when it isn't by hand there.</summary>
	internal string With, WithBehind;

	/// <summary>It's made to be walked through, so there should be somewhere to walk behind it.</summary>
	internal bool Walked;

	/// <summary>The number of the area that it leads to, for one between two of them. Those have a space of their own each, so it's gone through all at once.</summary>
	internal ulong To;
	internal StationWorld World;

	/// <summary>How long it's open for behind a creature.</summary>
	const float Patience = 2;

	readonly List<(SceneObject Drawn, int Bone)> pieces = new();
	readonly List<BoxCollider> leaves = new();

	/// <summary>What's solid of one that carries whoever stands on it, which goes wherever its pieces go.</summary>
	readonly List<(GameObject Holder, int Bone)> floors = new();
	float at;
	readonly List<BoxCollider> handles = new();
	bool open, touched, passing;
	TimeSince opened, occupied = 100;

	internal bool IsOpen => open;

	/// <summary>It's a bridge, which is walked on and not through.</summary>
	internal bool Carries => Source?.Carries == true;

	/// <summary>A bridge that's on its way goes on until it's there. It doesn't come back the same way as it goes.</summary>
	internal bool OnItsWay => Carries && at < (open ? Source.Opening : Source.Closing).Length - 1;

	StationWorld Beyond => To == 0 ? null : StationWorld.Find( Scene, To );

	// Out in space there's one to the area at the same place as the area's own to space, and only one of them is the way on
	// A bridge is only worked from its console
	bool IPressable.CanPress( IPressable.Event e ) => World.IsHere && !Carries && (To != 0 ? Beyond.IsValid() : !Passed);

	bool IPressable.Press( IPressable.Event e )
	{
		if ( To != 0 )
			return Beyond is { } area && e.Source.IsValid() && area.Arrive( e.Source.GameObject.Root, this );
		if ( LockFor( e ) is not null || !LeadsOn() )
		{
			if ( denied > 0.6f )
				Play( Heard[2] );
			denied = 0;
			return false;
		}
		Work( !open );
		return true;
	}

	TimeSince denied = 10;

	/// <summary>All it may be heard to do: opening, shutting and staying shut. Those without anything of their own sound like most do.</summary>
	internal string[] Heard => new[] { Sounds?.Open ?? "Play_Door_Sliding_DoubleDefault_Open", Sounds?.Close ?? "Play_Door_Sliding_DoubleDefault_Close", Sounds?.Locked ?? "Play_Obj_Door_Sliding_Locked" };

	/// <summary>In the game, doors are up to four times as loud as anyone who speaks. Here they're only a little louder.</summary>
	const float Loudest = 0.12f;

	/// <summary>Has it be heard to open or shut, here.</summary>
	internal void Sound( bool wide ) => Play( Heard[wide ? 0 : 1] );

	void Play( string sound )
	{
		if ( Application.IsHeadless || !World.IsHere )
			return;
		var at = Source?.Leaf is { } leaf ? WorldTransform.PointToWorld( leaf.Center ) : WorldPosition + Vector3.Up * 45;
		if ( !sound.EndsWith( "_LP" ) )
		{
			TyphonSpot.Leave( Scene, at, new[] { sound }, ceiling: Loudest );
			return;
		}
		// It goes on for as long as it moves
		var go = Scene.CreateObject( true );
		go.Name = "Door sound";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = at;
		TyphonSpot.Put( go, sound, 0.5f );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Source is null ? 2 : MathF.Max( (open ? Source.Opening : Source.Closing).Length / MathF.Max( Source.Rate, 1 ), 0.5f );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( !World.IsHere || Carries )
			return null;
		if ( To != 0 )
			return Beyond is { } area ? new IPressable.Tooltip( area.Level.Area.Title, "sensor_door", "Go through" ) : null;
		if ( Passed )
			return null;
		if ( !LeadsOn() )
			return new IPressable.Tooltip( Title, "lock", "Locked", false );
		if ( LockFor( e ) is { } with )
			return new IPressable.Tooltip( Title, "lock", $"Use the {with.ToLowerInvariant()}", false );
		return new IPressable.Tooltip( open ? "Close" : "Open", "sensor_door", Title );
	}

	/// <summary>What somebody has to open it with from where they are, or null when it's by hand.</summary>
	string LockFor( IPressable.Event e )
	{
		if ( With is null && WithBehind is null || (e.Ray?.Position ?? e.Source?.WorldPosition) is not { } from )
			return null;
		bool ahead = WorldTransform.PointToLocal( from ).x >= (Source.Leaf?.Center.x ?? 0);
		return (ahead ? With : WithBehind) is { } with && Reached( ahead ) ? with : null;
	}

	/// <summary>Everything that opens it, and whether that's ahead of it.</summary>
	internal readonly List<(StationSwitch Control, bool Ahead)> Controls = new();
	readonly (bool Can, TimeSince Looked)[] reached = { (false, 1000), (false, 1000) };

	/// <summary>Whether there's any place before it to use one of them from. The game has things standing in front of a few, and nobody should be shut in by that.</summary>
	bool Reached( bool ahead )
	{
		ref var known = ref reached[ahead ? 1 : 0];
		if ( known.Can || known.Looked < 3 )
			return known.Can;
		int side = ahead ? 1 : -1;
		var leaf = Source.Leaf ?? new BBox( new Vector3( -5, -40, 0 ), new Vector3( 5, 40, 90 ) );
		var front = WorldTransform.PointToWorld( new Vector3( (ahead ? leaf.Maxs.x : leaf.Mins.x) + side * 40, leaf.Center.y, MathF.Min( leaf.Center.z, 60 ) ) );
		known = (Controls.Any( x => x.Ahead == ahead && x.Control.IsValid() && From( x.Control ) ), 0);
		return known.Can;

		bool From( StationSwitch control )
		{
			var at = control.WorldTransform.PointToWorld( control.Around.Center );
			// One that isn't fitted to the door itself can be round a corner from it
			bool apart = Title == "Cargo container" || at.Distance( WorldTransform.PointToWorld( leaf.Center ) ) > leaf.Size.y / 2 + 60;
			foreach ( float away in new[] { 40f, 65f, 95f } )
			{
				foreach ( float up in new[] { 12f, -15f, 40f } )
				{
					for ( int yaw = 0; yaw < 360; yaw += 30 )
					{
						var eye = at + Rotation.FromYaw( yaw ).Forward * away + Vector3.Up * up;
						if ( !apart && (WorldTransform.PointToLocal( eye ).x * side <= 0
							|| Scene.Trace.Ray( front, eye ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc" ).IgnoreDynamic().Run() is { Hit: true } or { StartedSolid: true }) )
							continue;
						if ( apart && !Stands( eye ) )
							continue;
						foreach ( var hit in Scene.Trace.Ray( eye, at ).WithoutTags( "player", "npc" ).IgnoreDynamic().HitTriggers().RunAll() )
						{
							if ( hit.GameObject == control.GameObject )
								return true;
							if ( hit.Component is not Collider { IsTrigger: true } )
								break;
						}
					}
				}
			}
			return false;
		}

		// Somebody has to have room there
		bool Stands( Vector3 eye ) => !Scene.Trace.Box( new BBox( new Vector3( -14, -14, -34 ), new Vector3( 14, 14, 6 ) ), eye, eye + Vector3.Up * 0.1f ).WithoutTags( "player", "npc" ).IgnoreDynamic().Run().StartedSolid;
	}

	/// <summary>Whether whoever is here goes on to another area right through it.</summary>
	bool Passed
	{
		get
		{
			// The other areas may only be on their way
			if ( !passed && sincePassed > 1 )
				(passed, sincePassed) = (World.Doors.Any( x => x.To != 0 && x.Beyond.IsValid() && x.Before( this ) ), 0);
			return passed;
		}
	}
	bool passed;
	TimeSince sincePassed = 1000;

	/// <summary>Whether it can be opened at all.</summary>
	internal bool Works => !Passed && LeadsOn();

	/// <summary>Has it open or shut, for everybody.</summary>
	internal void Work( bool wide ) => Work( World.Unmoved( WorldPosition ), wide );

	/// <summary>Everybody has the station's things for themselves, so each of them has to open it.</summary>
	[Rpc.Broadcast]
	static void Work( Vector3 at, bool wide )
	{
		if ( StationWorld.DoorAt( Game.ActiveScene, at ) is not { } door )
		{
			// Theirs is only just being made
			StationMemory.Note( Game.ActiveScene, at, false, wide );
			return;
		}
		// The others shut by themselves
		if ( door.Stays <= 0 )
			StationMemory.Note( Game.ActiveScene, at, false, wide );
		(door.touched, door.passing) = (true, false);
		door.Turn( wide );
	}

	/// <summary>It's been left like that.</summary>
	internal void Put( bool wide )
	{
		(touched, passing, open, opened) = (true, false, wide, 0);
		if ( !Active || Source is null )
			return;
		at = (open ? Source.Opening : Source.Closing).Length - 1;
		// Its floors are there at once. They'd sweep away everything on their way otherwise
		foreach ( var (floor, _) in floors )
			floor.Enabled = false;
		Pose();
		foreach ( var (floor, _) in floors )
			floor.Enabled = true;
	}

	/// <summary>One that's only there for creatures in another area isn't to be seen.</summary>
	internal void Show( bool shown )
	{
		foreach ( var (piece, _) in pieces )
			piece.RenderingEnabled = shown;
	}

	void Turn( bool wide )
	{
		if ( wide )
			opened = 0;
		if ( open == wide )
			return;
		open = wide;
		if ( !Active )
			return;
		// Midway, it goes on from as far as it had come
		var (was, now) = open ? (Source.Closing, Source.Opening) : (Source.Opening, Source.Closing);
		at = (1 - Math.Clamp( at / MathF.Max( was.Length - 1, 1 ), 0, 1 )) * (now.Length - 1);
		Pose();
		Sound( wide );
	}

	/// <summary>A place to stand on the side of it that's in its own area, and the way that looks away from it.</summary>
	internal (Vector3 At, Rotation Way) Front()
	{
		(Vector3 At, Rotation Way) best = default;
		float most = float.MinValue;
		foreach ( int side in new[] { 1, -1 } )
		{
			var way = Rotation.LookAt( WorldRotation.Forward.WithZ( 0 ) * side, Vector3.Up );
			foreach ( float away in new[] { 75f, 115f, 45f, 165f } )
			{
				var at = WorldPosition + way.Forward * away + Vector3.Up * 24;
				var fits = Scene.Trace.Box( Body, at, at + Vector3.Down * 180 ).IgnoreDynamic().Run();
				// Those between areas face the one that they're part of. There should be room for them, and somewhere to go
				float worth = (side > 0 ? 300 : 0) + (World.Level.InAirlock( at + Vector3.Up * 40 ) ? 900 : World.Level.RoomOf( at + Vector3.Up * 40 ) >= 0 ? 400 : 0) - away * 0.5f - (fits.StartedSolid ? 2000 : 0)
					+ Scene.Trace.Ray( at + Vector3.Up * 30, at + Vector3.Up * 30 + way.Forward * 500 ).IgnoreDynamic().Run().Distance;
				if ( worth > most )
					(best, most) = ((fits.Hit && !fits.StartedSolid ? fits.EndPosition + Vector3.Up : at - Vector3.Up * 12, way), worth);
			}
		}
		return best;
	}

	/// <summary>How much room somebody needs.</summary>
	static readonly BBox Body = new( new Vector3( -15, -15, 0 ), new Vector3( 15, 15, 74 ) );

	protected override void OnEnabled()
	{
		if ( Source is null )
		{
			// Only something to press. How it looks is part of the area, and is in front of it
			press = AddComponent<BoxCollider>();
			press.IsTrigger = true;
			press.Static = true;
			Deepen( 34, 0 );
			return;
		}
		for ( int i = 0; i < Models.Length; i++ )
		{
			if ( Models[i] is not { MeshCount: > 0 } model )
				continue;
			var piece = new SceneObject( Scene.SceneWorld, model, WorldTransform );
			piece.Flags.CastShadows = true;
			piece.RenderingEnabled = World.IsHere;
			pieces.Add( (piece, Source.Pieces[i].Bone) );
			if ( Source.Pieces[i].Solids is not { Length: > 0 } )
				continue;
			var floor = new GameObject( GameObject, false, "Bridge" );
			floor.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
			floor.NetworkMode = NetworkMode.Never;
			floor.Tags.Add( "nonav" );
			floor.AddComponent<ModelCollider>().Model = model;
			floors.Add( (floor, Source.Pieces[i].Bone) );
		}
		foreach ( var box in Source.Leaves )
		{
			var leaf = AddComponent<BoxCollider>();
			leaf.Center = box.Center;
			leaf.Scale = Vector3.Max( box.Size, 2 );
			leaf.Static = true;
			leaves.Add( leaf );
		}
		// What's left to see of it beside the way through, and the frame there, for shutting it by hand
		foreach ( var box in Source.Aside )
			Handle( box );
		if ( Source.Leaf is { } whole )
		{
			foreach ( int side in new[] { -1, 1 } )
			{
				float edge = whole.Center.y + side * (whole.Size.y / 2 + 1);
				Handle( new BBox( new Vector3( whole.Mins.x - 5, edge - 5, whole.Mins.z + 20 ), new Vector3( whole.Maxs.x + 5, edge + 5, whole.Maxs.z ) ) );
			}
		}
		if ( StartsOpen && !touched )
			open = true;
		at = (open ? Source.Opening : Source.Closing).Length - 1;
		Pose();
		foreach ( var (floor, _) in floors )
			floor.Enabled = true;

		void Handle( BBox box )
		{
			var handle = AddComponent<BoxCollider>();
			handle.Center = box.Center;
			handle.Scale = Vector3.Max( box.Size + 2, 4 );
			handle.IsTrigger = handle.Static = true;
			handles.Add( handle );
		}
	}

	protected override void OnDisabled()
	{
		foreach ( var (piece, _) in pieces )
			piece.Delete();
		pieces.Clear();
		foreach ( var leaf in leaves.Where( x => x.IsValid() ) )
			leaf.Destroy();
		leaves.Clear();
		foreach ( var (floor, _) in floors.Where( x => x.Holder.IsValid() ) )
			floor.Destroy();
		floors.Clear();
		foreach ( var handle in handles.Where( x => x.IsValid() ) )
			handle.Destroy();
		handles.Clear();
		if ( press.IsValid() )
			press.Destroy();
		press = null;
	}

	BoxCollider press;
	TimeSince fitted = 1000;

	/// <summary>Has it be pressed on what somebody in front of it sees of it, which may be a good way ahead of where the game says that it is.</summary>
	internal void Fit()
	{
		if ( !press.IsValid() || fitted < 1 )
			return;
		fitted = 0;
		var from = WorldTransform.PointToLocal( Front().At );
		int side = from.x < 0 ? -1 : 1;
		float most = float.MinValue, face = 0;
		foreach ( float y in new[] { 0f, -22f, 22f } )
		{
			// The floor in front of it may be well below it
			foreach ( float z in new[] { 34f, 60f, from.z + 64 } )
			{
				var sees = Scene.Trace.Ray( WorldTransform.PointToWorld( new Vector3( from.x, y, z ) ), WorldTransform.PointToWorld( new Vector3( -16 * side, y, z ) ) ).IgnoreDynamic().Run();
				if ( sees.Hit && !sees.StartedSolid )
					most = MathF.Max( most, WorldTransform.PointToLocal( sees.HitPosition ).x * side );
			}
		}
		foreach ( var other in World.Doors )
		{
			if ( other.Source?.Leaf is { } leaf && Before( other ) )
				face = MathF.Max( face, leaf.Corners.Max( x => WorldTransform.PointToLocal( other.WorldTransform.PointToWorld( x ) ).x * side ) );
		}
		if ( most == float.MinValue )
			most = 30;
		// Not as far as whoever looks at it
		most = MathF.Max( MathF.Min( most + 4, MathF.Abs( from.x ) - 14 ), face + 4 );
		Deepen( MathF.Max( most, 10 ) * side, MathF.Min( from.z, 0 ) );
	}

	/// <summary>Whether another one that isn't to anywhere is right in front of it, as the hatches to space are.</summary>
	bool Before( StationDoor other ) => other.Source?.Leaf is { } leaf && MathF.Abs( WorldTransform.PointToLocal( other.WorldTransform.PointToWorld( leaf.Center ) ).y ) < 40
		&& WorldPosition.Distance( other.WorldTransform.PointToWorld( leaf.Center ) ) < 110;

	void Deepen( float front, float floor )
	{
		const float behind = 10;
		float ahead = MathF.Abs( front ), height = MathF.Max( Reach.z, 100 );
		press.Scale = new Vector3( ahead + behind, MathF.Max( Reach.y * 0.8f, 60 ), height - floor );
		press.Center = new Vector3( (ahead - behind) * 0.5f * MathF.Sign( front ), 0, (height + floor) * 0.5f );
	}

	/// <summary>Whether somebody is as far from its leaves as this, on either side, and not beside it.</summary>
	bool Near( Vector3 who, float within, out float past )
	{
		var from = WorldTransform.PointToLocal( who );
		var leaf = Source.Leaf ?? new BBox( new Vector3( -5, -40, 0 ), new Vector3( 5, 40, 90 ) );
		past = from.x - Math.Clamp( from.x, leaf.Mins.x, leaf.Maxs.x );
		return MathF.Abs( past ) < within && MathF.Abs( from.y - leaf.Center.y ) < leaf.Size.y / 2 + 14 && from.z > leaf.Mins.z - 60 && from.z < leaf.Maxs.z + 20;
	}

	/// <summary>It doesn't shut on somebody.</summary>
	internal void Hold( Vector3 who )
	{
		if ( Source is not null && !Carries && Near( who, 14, out _ ) )
			occupied = 0;
	}

	/// <summary>A creature that goes through it opens it, and one that only stands near it doesn't.</summary>
	/// <param name="way">How fast it goes where, or would without the door.</param>
	internal void Push( Vector3 who, Vector3 way )
	{
		if ( Source is null || Carries || !Near( who, 75, out float past ) )
			return;
		if ( MathF.Abs( past ) < 14 )
		{
			occupied = 0;
			if ( open )
				return;
		}
		float along = Vector3.Dot( way, WorldRotation.Forward );
		if ( MathF.Abs( along ) < 12 || past * along > 0 || MathF.Abs( along ) < way.Length * 0.4f )
			return;
		if ( open )
		{
			if ( passing )
				opened = 0;
		}
		else if ( LeadsOn() )
		{
			passing = true;
			Turn( true );
		}
	}

	bool leads;
	TimeSince looked = 1000;

	/// <summary>
	/// Whether there's a floor on both sides. The game has a few doors with a room behind them that was never finished,
	/// and whoever went in there would fall out of the station.
	/// </summary>
	bool LeadsOn()
	{
		if ( leads || !Walked )
			return true;
		// What's solid is made as somebody comes near, so it's looked at again until there is one
		if ( looked < 0.5f )
			return false;
		looked = 0;
		// What's behind a hatch to space is part of that
		if ( World.Doors.Any( x => x.To != 0 && x.Beyond.IsValid() && x.Before( this ) ) )
			return leads = true;
		var leaf = Source.Leaf ?? new BBox( new Vector3( -5, -40, 0 ), new Vector3( 5, 40, 90 ) );
		return leads = StationWorld.Floats( Scene, WorldPosition + Vector3.Up * 40, out _, out _ ) || Floor( leaf.Maxs.x, 1 ) && Floor( leaf.Mins.x, -1 );

		bool Floor( float face, int side ) => new[] { 30f, 60f }.Any( away =>
		{
			var from = WorldTransform.PointToWorld( new Vector3( face + side * away, leaf.Center.y, 40 ) );
			// The roof of another area far below isn't one
			return Scene.Trace.Ray( from, from + Vector3.Down * 480 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreDynamic().RunAll().Any( x => x.GameObject?.Parent == World.GameObject );
		} );
	}

	protected override void OnUpdate()
	{
		if ( Source is null )
			return;
		if ( open && occupied > 0.4f && (passing ? opened > Patience : Stays > 0 && (touched || !StartsOpen) && opened > Stays) )
		{
			passing = false;
			Turn( false );
		}
		// Whoever got into it while it was shutting
		else if ( !open && occupied < 0.2f && at < Source.Closing.Length * 0.8f )
			Turn( true );
		var frames = open ? Source.Opening : Source.Closing;
		bool still = at >= frames.Length - 1;
		if ( still )
			return;
		at = MathF.Min( at + Time.Delta * Source.Rate, frames.Length - 1 );
		Pose();
	}

	void Pose()
	{
		var frames = open ? Source.Opening : Source.Closing;
		int frame = Math.Clamp( (int)at, 0, frames.Length - 1 ), next = Math.Min( frame + 1, frames.Length - 1 );
		float part = at - frame;
		foreach ( var (piece, bone) in pieces )
			piece.Transform = WorldTransform.ToWorld( global::Transform.Lerp( frames[frame][bone], frames[next][bone], part, true ) );
		foreach ( var (floor, bone) in floors )
			floor.WorldTransform = WorldTransform.ToWorld( global::Transform.Lerp( frames[frame][bone], frames[next][bone], part, true ) );
		float along = at / MathF.Max( frames.Length - 1, 1 );
		foreach ( var leaf in leaves )
			leaf.Enabled = open ? along < 0.4f : along > 0.6f;
		foreach ( var handle in handles )
			handle.Enabled = open;
	}
}
