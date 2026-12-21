using System;

namespace Doom;

/// <summary>
/// A damaging sector floor (nukage, lava, blood).
/// </summary>
[Title( "Damage Floor" )]
[Category( "Doom" )]
[Icon( "local_fire_department" )]
public class DamageFloor : Component, Component.ITriggerListener
{
	[Property] public bool ExitsLevel { get; set; }
	[Property] public string DestinationMap { get; set; }
	private bool exited;
	protected bool Contains( IDamageable target ) => target is not null && _inside.ContainsKey( target );
	[Property] public float Damage { get; set; } = 10f;

	/// <summary>Seconds between hits: 32 tics.</summary>
	[Property] public float Interval { get; set; } = 32f / MovableSector.TicRate;

	// refcounted: so we can have multiple triggers on the same sector and not worry about event order
	private readonly Dictionary<IDamageable, int> _inside = new();

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() ) return;
		var target = other.GetComponentInParent<IDamageable>();
		if ( target is null || !other.GetComponentInParent<PlayerController>().IsValid() ) return;

		if ( _inside.Count == 0 && Interval > 0 ) _lastTick = CurrentTick();
		_inside[target] = _inside.GetValueOrDefault( target ) + 1;
	}

	void ITriggerListener.OnTriggerExit( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() ) return;
		var target = other.GetComponentInParent<IDamageable>();
		if ( target is null || !_inside.TryGetValue( target, out var count ) ) return;

		if ( count <= 1 ) _inside.Remove( target );
		else _inside[target] = count - 1;
	}

	protected override void OnDisabled() => _inside.Clear();

	private long CurrentTick() => (long)MathF.Floor( Time.Now / Interval );

	private long _lastTick;
	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || exited || _inside.Count == 0 || Interval <= 0 ) return;

		var tick = CurrentTick();
		if ( ExitsLevel )
		{
			foreach ( var player in _inside.Keys )
			{
				if ( player is not Component c || !c.IsValid() || player.Health is <= 0 or > 10 ) continue;
				exited = EpisodeEnding.Exit( this, DestinationMap );
				if ( exited ) return;
				break;
			}
		}
		if ( tick == _lastTick ) return;
		_lastTick = tick;

		foreach ( var target in _inside.Keys.ToArray() )
		{
			if ( target is not Component component || !component.IsValid() )
			{
				_inside.Remove( target );
				continue;
			}

			if ( target.Health <= 0 ) continue;
			if ( !ExitsLevel && component.GetComponent<RadiationSuit>() is { } suit && suit.Remaining > 0
				&& (Damage < 20 || Game.Random.Int( 0, 255 ) >= 5) ) continue;

			target.OnDamage( new DamageInfo
			{
				Attacker = GameObject,
				Origin = WorldPosition,
				Position = WorldPosition,
				Damage = ExitsLevel ? MathF.Min( Damage, MathF.Max( 0, target.Health - 1 ) ) : Damage,
			} );
		}
	}
}

public sealed class ExitDamageFloor : DamageFloor, Component.IDamageable.IEvents
{
	void IDamageable.IEvents.OnDamaging( IDamageable.DamageEvent hit )
	{
		if ( !Networking.IsHost || !ExitsLevel || !hit.Victim.IsValid() ) return;
		var target = hit.Victim.GetComponent<IDamageable>();
		if ( target is not { Health: > 0 } || !Contains( target ) ) return;
		hit.AcceptedDamage = MathF.Min( hit.AcceptedDamage, MathF.Max( 0, target.Health - 1 ) );
	}
}
