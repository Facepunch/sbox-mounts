using System;
using Sandbox.Npcs;

namespace EvolutionEngine;

/// <summary>A hazard that shocks every player and NPC near it.</summary>
[Title( "Shock Coil" ), Category( "Warframe" )]
public sealed class ShockCoil : Component, IPowered
{
	[Property] public float TipHeight { get; set; }
	[Property] public float Range { get; set; } = 200;
	[Property] public float Damage { get; set; } = 12;
	[Property] public float Interval { get; set; } = 1;
	[Property, Sync( SyncFlags.FromHost )] public bool Powered { get; set; } = true;

	TimeUntil _nextShock;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Powered || _nextShock > 0 ) return;
		_nextShock = Interval;
		var tip = WorldPosition + WorldRotation.Up * TipHeight;
		// Copied, because a death removes its victim from the scene.
		foreach ( var victim in Scene.GetAll<PlayerController>().Select( x => x.GameObject ).Concat( Scene.GetAll<BaseNpc>().Select( x => x.GameObject ) ).ToList() )
		{
			if ( !victim.IsValid() || EntityEffects.HealthOf( victim ) is not { Health: > 0 } target ) continue;
			var center = victim.GetBounds().Center;
			if ( center.Distance( WorldPosition ) > Range || !EntityEffects.CanSee( GameObject, tip, victim, center ) ) continue;
			var damage = new DamageInfo( Damage, GameObject, GameObject ) { Origin = tip, Position = center };
			damage.Tags.Add( "shock" );
			target.OnDamage( damage );
			ShowShock( center );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShock( Vector3 target )
	{
		const int segments = 6;
		var from = WorldPosition + WorldRotation.Up * TipHeight;
		var previous = from;
		for ( int i = 1; i <= segments; i++ )
		{
			var next = Vector3.Lerp( from, target, i / (float)segments ) + (i < segments ? Vector3.Random * 8 : Vector3.Zero);
			EntityEffects.Flash( Scene, previous, next, new Color( 0.5f, 0.8f, 1 ), 1.5f );
			previous = next;
		}
		EntityEffects.PlaySound( WorldPosition, "sounds/impacts/bullets/impact-bullet-metal.sound" );
	}
}
