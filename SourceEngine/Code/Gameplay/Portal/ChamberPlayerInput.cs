using System;
using System.Globalization;

namespace Source1.Portals;

/// <summary>Translate known chamber actions. Never execute map text as a console command.</summary>
[Hide]
public sealed class ChamberPlayerInput : Component, IMapInput
{
	readonly HashSet<MovementRestrictions> _players = [];

	internal TimeUntil NeurotoxinDeadline { get; private set; }

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		if ( !input.Equals( "Command", StringComparison.OrdinalIgnoreCase ) ) return null;
		var action = parameter.Trim().ToLowerInvariant();
		if ( hasUser && action is ("+duck" or "-duck") )
			return this.Call( nameof( SetDuck ), MapInputs.User( true ), new Doo.LiteralExpression { LiteralValue = action == "+duck" } );

		// Jump is edge-triggered. Releasing the key has no effect on the flight.
		if ( hasUser && action == "+jump" )
			return this.Call( nameof( Jump ), MapInputs.User( true ) );

		var args = action.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( args.Length is < 1 or > 2 || args[0] != "startneurotoxins" ) return null;
		var seconds = 180f;
		if ( args.Length == 2 && (!float.TryParse( args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds )
			|| !float.IsFinite( seconds ) || seconds < 0) ) return null;

		return this.Call( nameof( StartNeurotoxins ), new Doo.LiteralExpression { LiteralValue = seconds } );
	}

	public void StartNeurotoxins( float seconds )
	{
		if ( !Networking.IsHost ) return;
		NeurotoxinDeadline = seconds;
		foreach ( var screen in Scene.GetAllComponents<NeurotoxinCountdown>() )
			screen.Deadline = NeurotoxinDeadline;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || NeurotoxinDeadline.Absolute == 0 || NeurotoxinDeadline >= 0 ) return;

		// The chamber scene is activated by a destroyed core. Gas affects everyone in the chamber.
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.GetComponent<IDamageable>() is not { } target ) continue;
			var hit = new DamageInfo( 50 * Time.Delta, GameObject, GameObject ) { Position = player.WorldPosition };
			hit.Tags.Add( "nervegas" );
			target.OnDamage( hit );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void Jump( GameObject user )
	{
		if ( !user.IsValid() || user.GetComponent<PlayerController>() is not { IsProxy: false, JumpSpeed: > 0 } player ) return;
		player.Jump( Vector3.Up * player.JumpSpeed );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	public void SetDuck( GameObject user, bool held )
	{
		if ( !user.IsValid() || user.GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		var movement = held ? user.GetOrAddComponent<MovementRestrictions>() : user.GetComponent<MovementRestrictions>();
		if ( !movement.IsValid() ) return;
		if ( held ) _players.Add( movement );
		else _players.Remove( movement );
		movement.SetRestriction( this, held ? MovementTrigger.Restrictions.Duck : 0 );
	}

	protected override void OnDisabled()
	{
		foreach ( var movement in _players )
			if ( movement.IsValid() ) movement.SetRestriction( this, 0 );
		_players.Clear();
	}
}
