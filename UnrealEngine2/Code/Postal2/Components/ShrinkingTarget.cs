using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ShrinkingTarget : Component
{
	Vector3 initial;
	float scale, duration;
	TimeSince elapsed;

	internal void Begin( BaseNpc target, float fraction, float seconds )
	{
		initial = WorldScale;
		scale = fraction;
		duration = seconds;
		elapsed = 0;
		target.Health *= 0.5f;
		target.MaxHealth *= 0.5f;
		if ( target.Movement is { } movement && movement.IsValid() )
		{
			movement.WalkSpeed *= 0.5f;
			movement.RunSpeed *= 0.5f;
			if ( movement is FlyingLayer flyer ) flyer.Acceleration *= 0.5f;
		}

		var inventory = target.GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;
		var toss = (target.WorldRotation.Forward * 500 + Vector3.Up * 220) * Units.InchesPerUnit;
		foreach ( var weapon in inventory.Items.OfType<BaseCombatWeapon>().ToArray() )
		{
			inventory.Drop( weapon );
			if ( weapon.IsValid() && !weapon.IsHeld && weapon.GetComponent<Rigidbody>() is { } body )
				body.Velocity = toss;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || duration <= 0 ) return;
		float t = ((float)elapsed / duration).Clamp( 0, 1 );
		WorldScale = initial * (1 + (scale - 1) * t);
		if ( t >= 1 ) Destroy();
	}
}
