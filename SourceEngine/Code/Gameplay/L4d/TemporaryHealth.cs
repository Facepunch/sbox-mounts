using System;

namespace Source1.L4d;

[Hide]
public sealed class TemporaryHealth : Component, Component.IDamageable.IEvents
{
	const float SecondsPerPoint = 1 / 0.27f;
	[Sync( SyncFlags.FromHost )] float Remaining { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil NextDecay { get; set; }

	internal float PermanentHealth( IDamageable health ) => Math.Max( 1, health.Health - Remaining );

	internal void Clear() => Remaining = 0;

	internal void Add( IDamageable health, float points )
	{
		var amount = Math.Min( points, health.MaxHealth - health.Health );
		Remaining = Math.Min( Remaining, Math.Max( 0, health.Health - 1 ) ) + amount;
		health.Health += amount;
		NextDecay = SecondsPerPoint;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Remaining <= 0 || NextDecay > 0 ) return;
		var health = Npcs.HealthOf( GameObject );
		if ( health is null ) return;
		// Incoming damage spends permanent health first. Decay may never take the final hit point.
		Remaining = Math.Min( Remaining, Math.Max( 0, health.Health - 1 ) );
		if ( Remaining <= 0 ) return;
		var points = 1 + MathF.Floor( -(float)NextDecay / SecondsPerPoint );
		var lost = Math.Min( Remaining, points );
		health.Health -= lost;
		Remaining -= lost;
		NextDecay = (float)NextDecay + points * SecondsPerPoint;
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( Networking.IsHost && Remaining > 0 && hit.Victim == GameObject && Npcs.HealthOf( GameObject ) is { } health )
			Remaining = Math.Min( Remaining, Math.Max( 0, health.Health - 1 ) );
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( Networking.IsHost && death.Victim == GameObject ) Remaining = 0;
	}
}
