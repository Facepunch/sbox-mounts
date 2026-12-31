using System;

namespace EvolutionEngine;

/// <summary>A light that can be switched off, and that can heal the players around it.</summary>
[Title( "Switchable Lamp" ), Category( "Warframe" )]
public sealed class SwitchableLamp : Component, Component.IPressable, IPowered
{
	const float HealInterval = 0.5f;

	[Property] public string DisplayName { get; set; }
	[Property] public PointLight Light { get; set; }
	[Property] public float HealthPerSecond { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Powered { get; set; } = true;

	TimeUntil _nextHeal;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
		=> new( DisplayName, "lightbulb", Powered ? "Switch off" : "Switch on" );

	bool IPressable.Press( IPressable.Event e )
	{
		Toggle( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void Toggle( GameObject source )
	{
		if ( EntityEffects.UserOf( source, GameObject ).IsValid() ) Powered = !Powered;
	}

	protected override void OnUpdate()
	{
		if ( Light.IsValid() ) Light.Enabled = Powered;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Powered || HealthPerSecond <= 0 || _nextHeal > 0 || !Light.IsValid() ) return;
		_nextHeal = HealInterval;
		foreach ( var player in Scene.GetAll<PlayerController>() )
		{
			if ( player.WorldPosition.Distance( WorldPosition ) > Light.Radius ) continue;
			if ( EntityEffects.HealthOf( player.GameObject ) is { Health: > 0 } health && health.Health < health.MaxHealth )
				health.Health = Math.Min( health.MaxHealth, health.Health + HealthPerSecond * HealInterval );
		}
	}
}
