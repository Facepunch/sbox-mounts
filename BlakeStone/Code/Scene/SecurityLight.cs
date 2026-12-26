using Sandbox;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed class DirectTransport : BlakeUse
{
	[Property] public int Icon { get; set; }
	protected override void Operate( PlayerController player )
	{
		if ( World.Busy( player ) || Destination( World.MapSlot, Icon ) is not { } target ) return;
		if ( target.X < 0 ) { World.DirectFloor( player, target.Slot ); return; }
		var dest = World.WorldPosition + new Vector3( (target.X + .5f) * Tile, (target.Y + .5f) * Tile, 32 );
		var owner = player.Network.Owner ?? Connection.Local;
		if ( owner == null ) return;
		using ( Rpc.FilterInclude( owner ) ) Relocate( player.GameObject, dest );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Relocate( GameObject player, Vector3 dest )
	{
		if ( !player.IsValid() || player.IsProxy ) return;
		player.WorldPosition = dest;
		player.Transform.ClearInterpolation();
	}
}

public sealed class SecurityLight : Component
{
	[Property] public BlakeWorld World { get; set; }
	[Sync( SyncFlags.FromHost )] public bool Alerted { get; internal set; }
	SpriteRenderer renderer;
	int flash = -1;

	protected override void OnStart()
	{
		if ( Application.IsHeadless ) return;
		var lamp = new GameObject( GameObject, true, "Lamp" ) { LocalPosition = Vector3.Up * 10 };
		const float size = 52 * Height / 72;
		renderer = World.Billboard( lamp, size, size );
		renderer.Sprite = World.Image( 459 );
	}

	protected override void OnUpdate()
	{
		if ( !Alerted || !renderer.IsValid() ) return;
		int step = (int)Math.Floor( Time.Now / (20d / 70) ) & 1;
		if ( step == flash ) return;
		flash = step;
		renderer.Color = step == 0 ? new Color32( 255, 60, 60 ) : new Color32( 80, 15, 15 );
	}
}

public sealed partial class BlakeWorld
{
	[Property] public List<SecurityLight> Lights { get; set; } = [];
	float nextAreas, nextLight, lastNoise = -100;

	internal bool NoiseActive => Time.Now - lastNoise < .15f;

	Vector3 noiseOrigin;
	internal void MakeNoise( Vector3 origin )
	{
		lastNoise = Time.Now;
		noiseOrigin = origin;
	}

	internal bool WithinNoiseRadius( Vector3 position ) => (position - noiseOrigin).LengthSquared < 2000 * 2000;

	internal void TransformAreas( int x, int y, int change )
	{
		Areas.Transform( x, y, change );
		RecomputeAreas();
	}

	internal bool RecomputeAreas()
	{
		bool any = false;
		foreach ( var kit in players.Values ) kit.Reached = 0;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( p.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			var owner = p.Network.Owner ?? Connection.Local;
			var pos = p.WorldPosition - WorldPosition;
			if ( owner == null || pos.z < -4 || pos.z >= Height ) continue;
			any = true;
			Inventory( owner ).Reached = Areas.Reachable( Areas.Number( Cell( pos.x ), Cell( pos.y ), out _ ) );
		}
		return any;
	}

	void ServiceLights()
	{
		if ( !Networking.IsHost || Areas == null ) return;
		if ( Time.Now >= nextAreas )
		{
			nextAreas = Time.Now + 2;
			RecomputeAreas();
		}
		if ( Lights.Count == 0 || Time.Now < nextLight ) return;
		nextLight = Time.Now + .2f;
		if ( !NoiseActive ) return;
		ulong reached = 0;
		foreach ( var kit in players.Values ) reached |= kit.Reached;
		foreach ( var light in Lights )
		{
			if ( !light.IsValid() || light.Alerted ) continue;
			var pos = light.WorldPosition - WorldPosition;
			int area = Areas.Number( Cell( pos.x ), Cell( pos.y ), out _ );
			if ( (uint)area < 45 && (reached & (1UL << area)) != 0 ) light.Alerted = true;
		}
	}
}
