using System;

namespace Source1.L4d2;

/// <summary>Only lethal damage from the mounted infected starts a survivor knockdown.</summary>
public sealed class InfectedDeaths( Scene scene ) : GameObjectSystem<InfectedDeaths>( scene ), Component.IDamageable.IEvents
{
	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent death )
	{
		if ( !Networking.IsHost || death.Cancelled || !death.Victim.IsValid() ||
			!death.Victim.GetComponent<PlayerController>().IsValid() ) return;
		var weapon = death.DamageInfo.Weapon;
		if ( !weapon.IsValid() ) return;
		var infected = weapon.GetComponent<L4d.SpecialInfected>();
		if ( infected is not (L4d.Jockey or L4d.Charger or L4d.Witch or L4d.Tank or L4d.Boomer or L4d.Spitter)
			&& !weapon.GetComponent<L4d.AcidPool>().IsValid() && !weapon.GetComponent<L4d.TankRock>().IsValid() ) return;
		if ( infected is L4d.Witch && L4d.SpecialInfected.Skill == 3 ) return;
		if ( Npcs.HealthOf( death.Victim ) is not { } health || health.Health >= 1 ) return;
		var state = death.Victim.GetComponent<SurvivorDown>();
		if ( !state.IsValid() )
		{
			state = death.Victim.AddComponent<SurvivorDown>();
			death.Victim.Network.Refresh( state );
		}
		if ( state.Down || state.Strikes >= 2 ) return;
		death.Cancelled = true;
		state.Begin( health );
	}
}

[Hide]
public sealed class SurvivorDown : Component, Component.IPressable, Component.IDamageable.IEvents
{
	[Sync( SyncFlags.FromHost )] public bool Down { get; private set; }
	[Sync( SyncFlags.FromHost )] public int Strikes { get; internal set; }
	[Sync( SyncFlags.FromHost )] PlayerController Helper { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil Finish { get; set; }
	TimeUntil _bleed;
	TimeSince _lastRequest, _lastSend;
	IDisposable _controls;

	internal static bool IsDown( GameObject player ) => player.IsValid() && player.GetComponent<SurvivorDown>() is { Down: true };

	internal void Begin( IDamageable health )
	{
		GetComponent<L4d.TemporaryHealth>()?.Clear();
		health.Health = 300;
		Down = true;
		Strikes++;
		_bleed = 1;
		if ( GetComponent<L4d.InfectedGrab>() is { Riding: true } grab && grab.By.IsValid() )
			grab.By.GetComponent<L4d.JockeyLeap>()?.DismountDowned();
	}

	protected override void OnEnabled()
	{
		_controls = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, LimitActions, nameof( SurvivorDown ), "Downed survivor" );
	}

	protected override void OnDisabled() => _controls?.Dispose();

	void LimitActions()
	{
		if ( !Down || IsProxy || GetComponent<PlayerController>() is not { UseInputControls: true } ) return;
		Input.AnalogMove = Vector3.Zero;
		Input.SetAction( "duck", true );
		Input.Clear( "jump" );
		Input.Clear( "use" );
		Input.Clear( "attack2" );
		if ( GetComponent<BaseInventoryComponent>()?.ActiveItem is not L4d.Pistol )
			Input.Clear( "attack1" );
	}

	bool CanHelp( PlayerController player )
	{
		if ( !Down || !player.IsValid() || player.GameObject == GameObject || IsDown( player.GameObject ) ||
			Npcs.HealthOf( player.GameObject ) is not { Health: > 0 } || L4d.SpecialInfected.IsHeld( player.GameObject ) ||
			L4d.SpecialInfected.IsHeld( GameObject ) || player.WorldPosition.Distance( WorldPosition ) > 96 ) return false;
		var tr = Scene.Trace.Ray( player.EyePosition, WorldPosition + Vector3.Up * 24 )
			.IgnoreGameObjectHierarchy( player.GameObject ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return !tr.Hit;
	}

	bool IPressable.CanPress( IPressable.Event e ) => CanHelp( e.Source.GetComponentInParent<PlayerController>() );
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Down
		? new IPressable.Tooltip( "Revive survivor", "medical_services", Helper.IsValid() ? $"{MathF.Ceiling( Finish )}s" : "Hold use for 5 seconds" ) : null;

	bool IPressable.Press( IPressable.Event e )
	{
		Use( e.Source.GameObject, true );
		_lastSend = 0;
		return true;
	}

	bool IPressable.Pressing( IPressable.Event e )
	{
		if ( !Down ) return false;
		if ( _lastSend >= 0.15f )
		{
			Use( e.Source.GameObject, true );
			_lastSend = 0;
		}
		return true;
	}

	void IPressable.Release( IPressable.Event e ) => Use( e.Source.GameObject, false );

	void Use( GameObject source, bool active )
	{
		if ( Networking.IsActive ) Request( source, active );
		else if ( Networking.IsHost ) Assist( source?.GetComponentInParent<PlayerController>(), active );
	}

	[Rpc.Host]
	void Request( GameObject source, bool active )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.Network.Owner != Rpc.Caller ) return;
		Assist( player, active );
	}

	void Assist( PlayerController player, bool active )
	{
		if ( !player.IsValid() || (Helper.IsValid() && player != Helper) ) return;
		if ( !active || !CanHelp( player ) ) { Helper = null; return; }
		if ( !Helper.IsValid() ) Finish = 5;
		Helper = player;
		_lastRequest = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Down || Npcs.HealthOf( GameObject ) is not { Health: > 0 } health ) return;
		if ( Helper.IsValid() )
		{
			if ( _lastRequest > 0.5f || !CanHelp( Helper ) ) Helper = null;
			else if ( Finish <= 0 )
			{
				Helper = null;
				Down = false;
				health.Health = 1;
				var buffer = GetComponent<L4d.TemporaryHealth>();
				if ( !buffer.IsValid() )
				{
					buffer = GameObject.AddComponent<L4d.TemporaryHealth>();
					GameObject.Network.Refresh( buffer );
				}
				buffer.Add( health, 29 );
				return;
			}
		}
		if ( _bleed > 0 ) return;
		_bleed += 1;
		var alone = !Scene.GetAllComponents<PlayerController>().Any( p => p.GameObject != GameObject &&
			!IsDown( p.GameObject ) && Npcs.HealthOf( p.GameObject ) is { Health: > 0 } );
		health.OnDamage( new DamageInfo( alone ? 12 : 3, GameObject, GameObject ) { Position = WorldPosition } );
	}

	void IDamageable.IEvents.OnDamaged( IDamageable.DamageEvent hit )
	{
		if ( Networking.IsHost && Helper.IsValid() && hit.Victim == Helper.GameObject && hit.AcceptedDamage > 0 ) Helper = null;
	}

	void IDamageable.IEvents.OnDied( IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || death.Victim != GameObject ) return;
		Down = false;
		Helper = null;
		Strikes = 0;
	}
}
