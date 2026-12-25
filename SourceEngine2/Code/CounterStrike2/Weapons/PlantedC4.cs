using Sandbox;

namespace SourceEngine2.CounterStrike2;

public sealed class PlantedC4 : Component, Component.IPressable
{
	PlayerController defuser;
	TimeUntil defused, nextUse, nextBeep;
	TimeSince lastUse;

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new( "Defuse C4", "build", null );
	bool IPressable.Press( IPressable.Event e ) => Hold( e );
	bool IPressable.Pressing( IPressable.Event e ) => Hold( e );
	void IPressable.Release( IPressable.Event e ) => Use( e.Source.GameObject, false );

	bool Hold( IPressable.Event e )
	{
		if ( nextUse <= 0 )
		{
			nextUse = 0.1f;
			Use( e.Source.GameObject, true );
		}
		return true;
	}

	bool InReach( PlayerController player ) => player.IsOnGround && player.WorldPosition.DistanceSquared( WorldPosition ) <= 80 * 80;

	[Rpc.Host]
	void Use( GameObject source, bool held )
	{
		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || (Rpc.Caller != Connection.Local && Rpc.Caller != player.Network.Owner) ) return;
		if ( defuser.IsValid() && defuser != player ) return;
		if ( !held || !InReach( player ) ) { defuser = null; return; }
		if ( !defuser.IsValid() )
		{
			defused = 10;
			Play( "c4.disarmstart" );
		}
		defuser = player;
		lastUse = 0;
	}

	internal void Tick( float remaining )
	{
		if ( nextBeep <= 0 )
		{
			var interval = (remaining / 40).Clamp( 0.15f, 1 );
			Play( remaining > 10 ? "C4.PlantSound" : "C4.PlantSound_10sec", interval );
			nextBeep = interval;
		}
		if ( !defuser.IsValid() ) return;
		if ( lastUse > 0.35f || !InReach( defuser ) ) defuser = null;
		else if ( defused <= 0 )
		{
			Play( "c4.disarmfinish" );
			GameObject.Destroy();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Play( string name, float pulse = 0 )
	{
		if ( pulse > 0 ) GetComponent<Projectile>().Attach( "led", "explosions_fx/c4_timer_light", pulse );
		if ( WeaponLibrary.Sound( name ) is { } sound ) sound.Play( WorldPosition );
	}
}
