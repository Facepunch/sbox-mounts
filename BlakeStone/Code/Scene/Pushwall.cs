using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	internal Areas Areas { get; private set; }
	internal Pushwall Moving { get; set; }
	[Property] public List<BlakeDoor> Doors { get; set; } = [];
	[Property] public List<int> Blockers { get; set; } = [];
	readonly HashSet<int> consumed = [];

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		StartHearing();
		if ( Portable ) return;
		var mount = (BlakeStoneMount)Sandbox.Mounting.Directory.Get( "bstone" );
		environmentTime = Time.Now;
		barrierStamp = (int)MathF.Floor( Time.Now * 70 );
		Areas = new Areas( mount.Maps.Decode( MapSlot ) );
		StartCampaign();
		campaign.Floors.Remove( MapSlot, out var visit );
		ConnectCircuits();
		BlakeScene.Populate( this, visit != null );
		StartOutlets();
		StartEncounter();
		hints = new HintPools( Areas );
		if ( visit != null ) RestoreFloor( visit );
		else foreach ( var item in Bonuses ) if ( !item.Catalogue ) Stats.TotalPoints += Supplies.Points( item.Index );
		RecomputeAreas();
		nextAreas = Time.Now + 2;
	}

	internal bool Occupied( int x, int y )
	{
		if ( (uint)x >= 64 || (uint)y >= 64 || Areas.Tile( x, y ) is >= 1 and <= 105 || Blockers.Contains( y * 64 + x ) ) return true;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			var p = player.WorldPosition - WorldPosition;
			if ( Cell( p.x ) != x || Cell( p.y ) != y ) continue;
			var bounds = player.GameObject.GetBounds();
			if ( bounds.Maxs.z > WorldPosition.z && bounds.Mins.z < WorldPosition.z + Height ) return true;
		}
		return false;
	}

	internal static int Cell( float v ) => (int)MathF.Floor( v / Tile );

	void CheckTrigger( PlayerController player, Supplies kit )
	{
		var rel = player.WorldPosition - WorldPosition;
		int x = Cell( rel.x ), y = Cell( rel.y );
		bool entered = kit.Previous != (x, y);
		kit.Previous = (x, y);
		int code = Areas.Original( x, y );
		if ( code is < 158 or > 160 || rel.z < -4 || rel.z >= Height || consumed.Contains( y * 64 + x ) ) return;
		int icon = Level.GetCell( Areas.Map.Entities, x, y ).Value;
		int tx = 63 - (icon >> 8), ty = icon & 255;
		if ( OperateTarget( tx, ty, code == 158 ? 2 : code - 159, player, entered ) && code == 158 )
			consumed.Add( y * 64 + x );
	}

	bool OperateTarget( int x, int y, int operation, PlayerController player, bool entered )
	{
		if ( (uint)x >= 64 || (uint)y >= 64 ) return true;
		foreach ( var a in Actors )
		{
			if ( !a.IsValid() || a.Position.z < -4 || a.Position.z >= Height || Cell( a.Position.x ) != x || Cell( a.Position.y ) != y ) continue;
			if ( a.Health > 0 ) a.Trigger();
			return true;
		}
		foreach ( var door in Doors )
		{
			if ( !door.IsValid() || door.X != x || door.Y != y ) continue;
			door.UnlockAndOpen();
			return false;
		}
		if ( Areas.Original( x, y ) is >= 1 and <= 105 )
		{
			if ( entered )
				foreach ( var sw in Switches )
				{
					if ( !sw.IsValid() || sw.Cell != y * 64 + x ) continue;
					if ( operation == 2 || (operation == 1) == sw.Darkened ) Flip( sw.Code, player );
					break;
				}
			return false;
		}
		foreach ( var item in Bonuses )
		{
			if ( !item.IsValid() || item.Catalogue || item.Taken ) continue;
			var pos = item.WorldPosition - WorldPosition;
			if ( pos.z < -4 || pos.z >= Height || Cell( pos.x ) != x || Cell( pos.y ) != y ) continue;
			if ( item.Index is 26 or 31 ) item.Taken = true;
			break;
		}
		return true;
	}
}

public sealed class Pushwall : BlakeUse
{
	[Property] public int X { get; set; }
	[Property] public int Y { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Move ) )] public Vector3 Offset { get; private set; }
	int dx, dy, floor;
	float start;
	bool checkedSecond, activated;
	PlayerController activator;

	internal readonly record struct Snapshot( Vector3 Offset, int Dx, int Dy, int Floor, float Age, bool Crossing, bool Moving, Guid Owner );
	internal Snapshot Save() => new( Offset, dx, dy, floor, Time.Now - start, checkedSecond, World.Moving == this,
		activator.IsValid() ? (activator.Network.Owner ?? Connection.Local).Id : Guid.Empty );
	internal void Restore( Snapshot row )
	{
		activated = true;
		Offset = row.Offset;
		if ( !row.Moving ) return;
		World.Moving = this;
		dx = row.Dx;
		dy = row.Dy;
		floor = row.Floor;
		start = Time.Now - row.Age;
		checkedSecond = row.Crossing;
		owner = row.Owner;
	}
	Guid owner;
	internal bool Activated => activated;

	protected override void OnStart() => Move( default, Offset );
	void Move( Vector3 previous, Vector3 value ) => LocalPosition = new Vector3( (X + .5f) * Tile, (Y + .5f) * Tile, 0 ) + value;

	protected override void Operate( PlayerController player )
	{
		if ( activated || World.Moving.IsValid() ) return;
		float yaw = (player.EyeAngles.yaw % 360 + 360) % 360;
		(dx, dy) = yaw switch { < 45 or >= 315 => (1, 0), < 135 => (0, 1), < 225 => (-1, 0), _ => (0, -1) };
		World.TransformAreas( X, Y, 1 );
		if ( World.Occupied( X + dx, Y + dy ) ) return;
		World.Moving = this;
		activated = true;
		start = Time.Now;
		activator = player;
		floor = 107;
		Reserve( 1 );
	}

	void Reserve( int step ) => World.Areas.Set( X + dx * step, Y + dy * step, World.Areas.Original( X, Y ) );

	void Vacate( int step )
	{
		if ( !activator.IsValid() ) activator = World.ResolvePlayer( owner );
		if ( activator.IsValid() )
		{
			var pos = activator.WorldPosition - World.WorldPosition;
			int area = World.Areas.Number( BlakeWorld.Cell( pos.x ), BlakeWorld.Cell( pos.y ), out bool hidden );
			if ( area >= 0 ) floor = area + (hidden ? 162 : 108);
		}
		World.Areas.Set( X + dx * step, Y + dy * step, floor );
		World.RecomputeAreas();
	}

	internal void Step()
	{
		float distance = (Time.Now - start) / (128f / 70);
		if ( !checkedSecond && distance >= 1 )
		{
			checkedSecond = true;
			Vacate( 0 );
			if ( World.Occupied( X + 2 * dx, Y + 2 * dy ) )
			{
				Finish( 1 );
				return;
			}
			Reserve( 2 );
		}
		if ( distance >= 2 )
		{
			Vacate( 1 );
			Finish( 2 );
		}
		else Offset = new Vector3( dx, dy, 0 ) * (Tile * distance);
	}

	void Finish( int tiles )
	{
		Offset = new Vector3( dx, dy, 0 ) * (Tile * tiles);
		World.Moving = null;
		activator = null;
	}
}
