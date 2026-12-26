using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed class BlakeEnvironment : Component
{
	[Property] public BlakeWorld World { get; set; }
	[Property] public int Kind { get; set; }
	[Property] public int Page { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Show ) )] public int Phase { get; private set; }
	SpriteRenderer image;
	double epoch, remaining, tics;
	double? steam;
	internal readonly record struct Snapshot( int Phase, double Epoch, double Remaining, double Tics, double? Steam );
	internal Snapshot Save() => new( Phase, epoch - Time.Now, remaining, tics, steam - Time.Now );
	bool restored;
	internal void Restore( Snapshot row )
	{
		restored = true;
		Phase = row.Phase;
		epoch = row.Epoch + Time.Now;
		remaining = row.Remaining;
		tics = row.Tics;
		steam = row.Steam + Time.Now;
	}
	static int Rnd() => Game.Random.Int( 0, 255 );

	protected override void OnStart()
	{
		if ( Networking.IsHost && !restored )
		{
			Phase = Kind is 4 or 5 ? Rnd() % 3 : 0;
			epoch = Time.Now - Phase * 30d / 70;
			remaining = Kind <= 2 ? 5 + Rnd() % 10 : Kind == 3 ? (2 + Rnd() % 3) * 60 : 240;
		}
		else if ( !Networking.IsHost && World.IsValid() ) World.EnvironmentObjects.Add( this );
		if ( Application.IsHeadless || !World.IsValid() ) return;
		const float size = 52 * Height / 72;
		image = World.Billboard( GameObject, size, size );
		Show( 0, Phase );
	}
	protected override void OnDestroy()
	{
		if ( World.IsValid() ) World.EnvironmentObjects.Remove( this );
	}

	void Show( int old, int phase )
	{
		if ( image.IsValid() ) image.Sprite = World.Image( Page + phase );
	}

	internal void Step( double dt, double now )
	{
		if ( Kind <= 3 )
		{
			remaining -= dt * 70;
			if ( remaining > 0 ) return;
			if ( Kind != 3 )
			{
				Phase = (Phase + 1) % 4;
				remaining = 5 + Rnd() % 10;
			}
			else if ( Phase == 0 || (Rnd() & 15) != 0 )
			{
				Phase = 1 + (Rnd() & 1);
				remaining = 2 + Rnd() % 2;
			}
			else
			{
				Phase = 0;
				remaining = (4 + Rnd() % 10) * 60;
			}
		}
		else if ( Kind <= 5 )
		{
			int phase = (int)Math.Floor( (now - epoch) * 70 / 30 ) % 3;
			if ( phase != Phase ) Phase = phase;
			tics += dt * 70;
			while ( tics >= 1 )
			{
				tics--;
				if ( (Rnd() & 7) != 7 || phase != 2 ) continue;
				foreach ( var player in Scene.GetAllComponents<PlayerController>() )
				{
					if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ) continue;
					var p = player.WorldPosition - World.WorldPosition;
					if ( p.z < -4 || p.z >= Height || BlakeWorld.Distance( p, LocalPosition ) != 0 ) continue;
					var hit = new DamageInfo( 4, GameObject, GameObject ) { Position = player.WorldPosition };
					hit.Tags.Add( "acid" );
					victim.OnDamage( hit );
					if ( !IsValid || !World.IsValid() ) return;
				}
			}
		}
		else if ( steam is double start )
		{
			int frame = ((now - start) * 70) switch
			{
				< 1 => 1,
				< 15 => 2,
				< 29 => 3,
				< 43 => 2,
				< 57 => 3,
				< 73 => 4,
				_ => 0
			};
			if ( frame == 0 ) steam = null;
			if ( Phase != frame ) Phase = frame;
		}
		else if ( World.VisiblePlayer( WorldPosition, true ) )
		{
			remaining -= dt * 70;
			if ( remaining <= 0 )
			{
				steam = now;
				Phase = 1;
				remaining = Rnd() << 3;
			}
			else remaining -= dt * 70;
		}
	}
}

public sealed partial class BlakeWorld
{
	public List<BlakeEnvironment> EnvironmentObjects { get; } = [];
	double environmentTime;
	Func<int, int, double?> fraction;

	double? DoorAt( int x, int y )
	{
		foreach ( var d in Doors ) if ( d.IsValid() && d.X == x && d.Y == y ) return d.Fraction;
		return null;
	}

	internal bool SourceLine( Vector3 from, Vector3 to )
	{
		var a = from - WorldPosition;
		var b = to - WorldPosition;
		return a.z >= -4 && a.z < Height && b.z >= -4 && b.z < Height &&
			Sight.Clear( Areas.Map, a.x / 86.4, a.y / 86.4, b.x / 86.4, b.y / 86.4, fraction ??= DoorAt );
	}

	internal bool VisiblePlayer( Vector3 position, bool includeIgnored = false )
	{
		var v = position - WorldPosition;
		int area = Areas.Number( Cell( v.x ), Cell( v.y ), out _ );
		if ( (uint)area >= 45 ) return false;
		ulong reached = 0;
		foreach ( var kit in players.Values ) reached |= kit.Reached;
		if ( (reached & 1UL << area) == 0 ) return false;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			if ( !includeIgnored && !BlakeActor.SourcePlayer( player ) ) continue;
			if ( player.EyeAngles.Forward.Dot( position - player.EyePosition ) >= 0 && SourceLine( position, player.WorldPosition ) ) return true;
		}
		return false;
	}

	void ServiceEnvironment()
	{
		if ( !Networking.IsHost || Areas == null || EnvironmentObjects.Count == 0 ) return;
		double now = Time.Now, dt = now - environmentTime;
		if ( dt < 1d / 70 ) return;
		environmentTime = now;
		foreach ( var e in EnvironmentObjects )
		{
			if ( e.IsValid() ) e.Step( dt, now );
			if ( !IsValid ) return;
		}
	}
}
