using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record Control( int Index, int Kind, int RegionId, Vector3 Position, Vector3 Axis,
		float Speed, float Distance, int State, int Slot, bool Locked, bool Nudge, float[] Stops, float[] Waits,
		ScriptAction[] Actions, bool Enter = false, bool Transfer = false, float Wait = 0, Vector3 Pivot = default, PanelSurface Panel = null );

	internal Control[] Controls( Region[] regions, bool gall = false ) => DecodeControls( regions, gall, true );

	Control[] DecodeControls( Region[] regions, bool gall, bool includeDoors )
	{
		var groups = ReadGroups();
		var info = groups.Find( g => g.Type == 0x496e666f );
		var doors = groups.Find( g => g.Type == 0x446f6f72 );
		var result = new Control[info.Count + (includeDoors ? doors.Count : 0)];
		var actions = ReadActions();
		for ( int i = 0; i < result.Length; i++ )
		{
			bool door = i >= info.Count;
			int p = objectOrigin + (door ? doors.Offset + (i - info.Count) * doors.Stride : info.Offset + i * info.Stride);
			float F( int k ) => BitConverter.Int32BitsToSingle( Big( p + k ) );
			int type = door ? -1 : Big( p + 100 ) >> 16;
			if ( !(gall && type is 1 or 11) && type is not (-1 or 0 or 2 or 3 or 4 or 7 or 8 or 9) ) continue;
			int region = Big( p + (door ? 92 : 96) );
			if ( region == 0 && !(gall && type == 4) ) continue;
			int address = region == 0 ? 0 : Payload( region, 52 );
			int id = region == 0 ? -1 : Big( address - 4 );
			Require( id == -1 || (uint)id < regions.Length );
			if ( door )
			{
				Require( doors.Stride == 144 && F( 132 ) == 6 && Big( p + 136 ) is 0 or 1 );
				result[i] = new( i, type, id, Position( p + 108, true ), Vector3.Up, F( 132 ), 0,
					Big( p + 136 ) >> 16, 0, false, true, [], [], [] );
				continue;
			}
			var stops = new List<float>();
			var waits = new List<float>();
			for ( int j = 0; j < 16 && F( 184 + j * 12 ) != -4; j++ )
			{
				stops.Add( F( 180 + j * 12 ) );
				waits.Add( F( 184 + j * 12 ) );
			}
			if ( !gall && type is 7 or 8 )
			{
				// 49E433 resolves the receiver through tag 19 after a tag 18 hit.
				Require( (Big( address + 12 ) & 8) != 0 && regions[id].Tags.Contains( 18 ) && regions[id].Tags.Contains( 19 ) &&
					regions[id].Value( 19 ) == p - objectOrigin );
			}
			int state = Big( p + 156 );
			var axis = type == 4 ? Vector3.Up : Position( p + 140, true );
			// DATA05's six generators rotate continuously around the PC Z axis.
			if ( type == 0 ) Require( gall ? axis.Length > 0 && F( 164 ) != 0 : axis == Vector3.Up && stops.Count == 0 && F( 164 ) > 0 );
			// 49E5BE and 49EDE9 dispatch through region tag 20. Info's own
			// flags do not identify which region accepts a nudge or entrance.
			int flags = region == 0 ? 0 : Big( address + 12 );
			bool bound = id >= 0 && regions[id].Tags.Contains( 20 ) && regions[id].Value( 20 ) == p - objectOrigin;
			result[i] = new( i, type, id, Position( p + 116, true ), axis, type == 0 && stops.Count == 0 ? F( 164 ) : MathF.Abs( F( 164 ) ),
				F( 168 ), state >> 16, state & 65535, Big( p + 160 ) < 0, bound && (flags & 0x40) != 0,
				stops.ToArray(), waits.ToArray(), actions.Where( a => a.Owner == i && a.Target != 0 ).ToArray(),
				bound && (flags & 0x10) != 0, (flags & 0x1400) == 0x1400, F( 152 ), Position( p + 104, true ),
				// 49E3C4 walks the current region's tag 7 list. Retain only the
				// inverse panel links, never the level or its decoded region graph.
				!gall && type is 7 or 8 ? ReadPanel( regions, id, i ) : null );
		}
		return result;
	}

	internal sealed partial record PanelSurface( int[] Floors, Face? Housing, int Record, int ActivePicture );

	PanelSurface ReadPanel( Region[] regions, int id, int index )
	{
		var floors = regions.Where( r => r.Links.Contains( id ) ).Select( r => r.Id ).ToArray();
		// DATA05 uses separate tag 3 movement shells in front of tag 18.
		// Only the first face of 637 is the front. Its second is a side wall.
		Face? housing = null;
		if ( index is >= 35 and <= 40 )
		{
			int record = index switch { 35 => 637, 36 => 641, 37 => 640, 38 => 749, 39 => 747, _ => 746 };
			int floor = index <= 37 ? 71 : 55;
			Require( floors.Contains( floor ) && GeometryFor( regions[floor], 3 ).Contains( record ) );
			ReadFaces( record, face => housing ??= face );
			Require( housing is { Corners: 4 } );
		}
		var region = regions[id];
		if ( !region.Tags.Contains( 21 ) && !region.Tags.Contains( 22 ) ) return new( floors, housing, -1, -1 );
		// 47C1F7, 47C294 and 42AE50. Tag 21 addresses a prefixed
		// descriptor list. Tag 22 identifies a material, not a picture ID.
		int list = Payload( region.Value( 21 ), 8 );
		int material = region.Value( 22 );
		Require( material >> 24 == 7 && Big( list + 4 ) == 0 );
		int address = Pointer( header + 44 ) + 12 * (material & 0xffffff);
		int Descriptor( int value )
		{
			Require( value >> 24 == 8 );
			int at = Pointer( header + 48 ) + 16 * (value & 0xffffff);
			Require( at < Pointer( header + 20 ) );
			return at;
		}
		Require( Pointer( address + 8 ) == Descriptor( Big( list - 4 ) ) );
		int visible = GeometryFor( region, 9 ).Single( i => Word( Record( i ) + 36 ) != 0 &&
			Pointer( Record( i ) + 36 ) == address );
		return new( floors, housing, visible, Word( Descriptor( Big( list ) ) + 8 ) );
	}

	internal List<Part> MovingParts( Region region, out Vector3 position, int tag = 14 )
	{
		var root = ReadRoot( region.Value( tag ), default );
		position = root.Translation;
		int node = root.Node;
		int count = NodeInfo( node ).Count;
		Require( count > 0 || tag == 15 );
		var parts = new List<Part>();
		for ( int i = 0; i < count; ++i )
			parts.AddRange( DetailParts( Pointer( Pointer( node + 16 ) + i * 4 ) ) );
		if ( tag == 14 && region.Tags.Contains( 15 ) && region.Tags.Contains( 25 ) )
		{
			var top = MovingParts( region, out var at, 15 );
			if ( top.Count == 1 && top[0].Record is 1488 or 1493 )
			{
				Require( at == position );
				parts.Add( top[0] );
			}
		}
		return parts;
	}
}

public sealed partial class EchoControl : Component, Component.IPressable
{
	[Property] public int Index { get; set; }
	[Property] public EchoEncounter Encounter { get; set; }
	[Property] public GallScreen Screen { get; set; }
	internal LevelData.Control Source;
	int state;
	public int State
	{
		get => state;
		private set
		{
			if ( state == value ) return;
			state = value;
			if ( Source?.Panel is { Record: >= 0 } ) SetPanelFrame( state is 5 or 6 or 7 or 9 or 10 );
		}
	}
	partial void SetPanelFrame( bool active );
	public int Slot { get; private set; }
	public float Distance { get; private set; }
	bool locked;
	float wait, speed;

	internal void Bind( LevelData.Control src )
	{
		Source = src;
		speed = src.Speed;
		State = src.State;
		Slot = src.Slot;
		Distance = src.Distance;
		locked = src.Locked;
		if ( Encounter.Level is 14 or 15 && src.RegionId >= 0 && src.Kind is not (9 or 11) ) ApplyPose();
		wait = src.Wait;
	}

	bool IPressable.CanPress( IPressable.Event e ) => Networking.IsHost && Ready && Source.Panel == null;
	bool IPressable.Press( IPressable.Event e )
	{
		if ( Ready && Source.Panel == null && Networking.IsHost ) Activate();
		return false;
	}

	bool Ready => Source != null && !locked && Source.Kind switch
	{
		-1 => State != 1, 7 => State == 4, 8 => State is 4 or 5,
		2 or 3 or 4 => State == 0 && Source.Nudge && Source.Stops.Length > 0,
		_ => false
	};

	internal void Activate()
	{
		if ( !Ready ) return;
		if ( Source.Kind is 7 or 8 )
		{
			State = State == 4 ? 8 : 9;
			Encounter.Play( EchoEncounter.Cue.Latch, WorldPosition );
		}
		else if ( Source.Kind == -1 )
		{
			State = 1;
			Encounter.Play( EchoEncounter.Cue.Door, WorldPosition );
			Encounter.Noise( WorldPosition, 2500 );
		}
		else Select( Slot + 1 );
	}

	internal void Trigger()
	{
		if ( locked ) return;
		if ( Source.Kind == 9 ) Dispatch();
		else if ( State == 0 ) Select( Slot + 1 );
	}

	void Select( int slot )
	{
		if ( Source.Stops.Length == 0 ) return;
		if ( (uint)slot >= Source.Stops.Length ) slot = 0;
		bool same = slot == Slot && Distance == Source.Stops[slot];
		Slot = slot;
		if ( same ) Hold();
		else State = Source.Stops[slot] < Distance ? 3 : 2;
	}

	void Hold()
	{
		wait = Source.Waits[Slot];
		State = wait == -1 ? 0 : wait < 0 ? -1 : 1;
	}

	partial void StartDeparture( int objectIndex, int animationIndex );

	void Dispatch()
	{
		foreach ( var action in Source.Actions )
		{
			if ( action.Slot != Slot ) continue;
			if ( action.Binding.Type == 0x48756d6e )
			{
				Encounter.PlayerAction( Source, action );
				continue;
			}
			if ( action.Binding.Type == 0x44666f62 )
			{
				if ( Encounter.Level == 4 && action.Linked.Type == 0x416e696d && action.Opcode == 0x4d737431 )
					StartDeparture( action.Binding.Index, action.Linked.Index );
				if ( Encounter.Level is 14 or 15 && action.Opcode == 0x446f6e65 )
				{
					foreach ( var panel in Scene.GetAllComponents<GallSwitch>() )
						if ( panel.Encounter == Encounter && panel.ObjectIndex == action.Binding.Index ) panel.ResetPanel();
				}
				if ( Encounter.Level == 15 && action.Opcode == 0x4d737431 )
				{
					if ( Encounter.Flight.IsValid() ) Encounter.Flight.Activate( action.Binding.Index );
					if ( Encounter.Fett.IsValid() ) Encounter.Fett.Activate( action.Binding.Index );
					if ( Encounter.Slave.IsValid() ) Encounter.Slave.Activate( action.Binding.Index );
				}
				var walker = EchoBase.MapWalker( Encounter.Level );
				if ( walker != null && action.Binding.Index == walker.ObjectIndex &&
					action.Opcode == 0x4d737431 && Encounter.Walker.IsValid() ) Encounter.Walker.Wake();
				continue;
			}
			if ( action.Binding.Type != 0x496e666f ) continue;
			var other = Encounter.Controls[action.Binding.Index];
			if ( !other.IsValid() ) continue;
			if ( other.locked && action.Opcode is not (0x4d737430 or 0x4d737431 or 0x52536574) ) continue;
			switch ( action.Opcode )
			{
				case 0x53706443: other.speed = MathF.Abs( BitConverter.Int32BitsToSingle( action.Operand ) ); break;
				case 0x47746f4e: other.Select( other.Slot + 1 ); break;
				case 0x47746f53: other.Select( action.Operand ); break;
				case 0x54726967 when other.State == 0: other.Select( other.Slot + 1 ); break;
				case 0x446f6e65 when other.Source.Kind == 7: other.State = 4; break;
				case 0x4d737430: other.locked = true; break;
				case 0x4d737431: other.locked = false; break;
				case 0x52536574:
					// 47C6A7 selects the operand and performs one immediate
					// update at 100000 units/s, including destination actions.
					other.Select( action.Operand );
					other.Advance( Time.Delta, 100000 );
					break;
			}
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Source == null ) return;
		if ( !Networking.IsHost )
		{
			if ( liftTarget is float target && target != Distance )
			{
				float step = Source.Speed * Time.Delta;
				SetDistance( Math.Abs( target - Distance ) <= step ? target :
					Distance + (target > Distance ? step : -step) );
			}
			return;
		}
		if ( Source.Kind == 9 || State <= 0 && Source.Kind != 11 ) return;
		if ( Encounter.Level is 14 or 15 && !Encounter.CombatPlayer.IsValid() ) return;
		if ( Source.Kind == 11 )
		{
			if ( locked || (wait -= Time.Delta) >= 0 ) return;
			wait = speed;
			if ( ++Slot >= Screen.Frames.Length ) Slot = 0;
			Screen.GetComponent<ModelRenderer>().Model = Screen.Frames[Slot];
			return;
		}
		Advance( Time.Delta, speed );
	}

	void Advance( float dt, float speed )
	{
		if ( locked ) return;
		if ( Source.Kind == 0 && Source.Stops.Length == 0 )
		{
			// 47B3DD and 47BB35. Transform around the authored pivot before
			// applying the part's origin. Collision follows the same object.
			Distance += speed * dt;
			ApplyPose();
			return;
		}
		if ( Source.Kind is 7 or 8 )
		{
			if ( State == 8 ) State = 11;
			else if ( State == 9 ) State = 10;
			else if ( State is 10 or 11 )
			{
				State = State == 10 ? 4 : Source.Kind == 7 ? 7 : 5;
				Dispatch();
			}
			return;
		}
		if ( Source.Kind == -1 )
		{
			if ( State == 1 && Distance > 8 ) { State = 2; wait = 3; }
			else if ( State == 1 ) Distance += Source.Speed * dt;
			else if ( State == 2 )
			{
				wait -= dt;
				if ( wait <= 0 ) { State = 3; Encounter.Play( EchoEncounter.Cue.Door, WorldPosition ); }
			}
			else if ( State == 3 )
			{
				Distance -= Source.Speed * dt;
				if ( Distance < 0 ) { Distance = 0; State = 0; }
			}
		}
		else if ( State is 2 or 3 )
		{
			float goal = Source.Stops[Slot];
			Distance += (State == 2 ? 1 : -1) * dt * speed;
			if ( speed == 0 || (State == 2 ? Distance > goal : Distance < goal) )
			{
				Distance = goal;
				Dispatch();
				Hold();
			}
		}
		// 47B565 consumes time on the arrival tick, including a zero wait.
		if ( Source.Kind != -1 && State == 1 )
		{
			wait -= dt;
			if ( wait < 0 ) Select( Slot + 1 );
		}
		ApplyPose();
	}

	// An initial snapshot positions the world for a join. Thereafter network
	// packets may cover several physics ticks. Moving the collision by that
	// whole delta in one tick imparts a spurious velocity to the passenger.
	float? liftTarget;
	internal void RestoreDistance( float at )
	{
		if ( Encounter.Level == 4 && Source is { Transfer: true, Kind: 4 } )
		{
			bool first = !liftTarget.HasValue;
			liftTarget = at;
			if ( !first ) return;
		}
		SetDistance( at );
	}

	void SetDistance( float at )
	{
		if ( Distance == at ) return;
		Distance = at;
		ApplyPose();
	}

	void ApplyPose()
	{
		if ( Source.Kind is 0 or 1 )
		{
			LocalRotation = Rotation.FromAxis( Source.Axis, Distance );
			LocalPosition = (Source.Pivot + LocalRotation * (Source.Position - Source.Pivot)) * PcMeshes.Scale;
		}
		else if ( Source.Speed > 0 && Source.RegionId >= 0 ) LocalPosition = (Source.Position + Source.Axis * Distance) * PcMeshes.Scale;
		else return;
		if ( Encounter.Motion.IsValid() ) Encounter.Motion.Publish( this );
	}

	protected override void OnDestroy() => Source = null;
}
