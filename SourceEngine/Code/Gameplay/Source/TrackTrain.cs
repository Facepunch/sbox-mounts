using System;
using System.Globalization;

namespace Source1;

[Hide]
public sealed class TrackNode : Component, IMapInput
{
	[Property] public TrackNode Next { get; set; }
	[Property] public TrackNode Previous { get; set; }
	[Property] public TrackNode Alternate { get; set; }
	[Property] public bool AlternateReverse { get; set; }
	[Property] public bool AlternateActive { get; set; }
	[Property] public bool Disabled { get; set; }
	[Property] public Doo OnPass { get; set; }

	internal TrackNode NextInDirection( bool forward )
	{
		if ( AlternateActive && AlternateReverse != forward && Alternate.IsValid() ) return Alternate;
		return forward ? Next : Previous;
	}

	public void SetDisabled( bool disabled ) => Disabled = disabled;
	public void SetAlternate( bool active ) => AlternateActive = active;
	public void ToggleAlternate() => AlternateActive = !AlternateActive;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enablealternatepath" => this.Call( nameof( SetAlternate ), new Doo.LiteralExpression { LiteralValue = true } ),
		"disablealternatepath" => this.Call( nameof( SetAlternate ), new Doo.LiteralExpression { LiteralValue = false } ),
		"togglealternatepath" => this.Call( nameof( ToggleAlternate ) ),
		"enablepath" => this.Call( nameof( SetDisabled ), new Doo.LiteralExpression { LiteralValue = false } ),
		"disablepath" => this.Call( nameof( SetDisabled ), new Doo.LiteralExpression { LiteralValue = true } ),
		_ => null
	};

	// OnPass's activator is the train that reached this node.
	public void SetTrainSpeed( GameObject activator, float fraction )
	{
		if ( activator.IsValid() ) activator.GetComponent<TrackTrain>()?.SetSpeed( fraction );
	}

	internal void Pass( GameObject train ) => RunDoo( OnPass, c => c.SetArgument( "user", train ) );
}

[Hide]
public sealed class TrackTrain : MovingBrush, IMapInput
{
	[Property] public TrackNode StartNode { get; set; }
	[Property] public float InitialSpeed { get; set; }
	[Property] public float MaxSpeed { get; set; }
	[Property] public float Height { get; set; }
	[Property] public SoundEvent MoveSound { get; set; }
	[Property] public SoundEvent StopSound { get; set; }

	TrackNode _from, _to;
	bool _forward;
	float _speed;
	SoundHandle _sound;

	internal Vector3 PositionAt( TrackNode node ) => node.WorldPosition + Vector3.Up * Height;

	protected override void OnStart()
	{
		if ( !Networking.IsHost || !StartNode.IsValid() ) return;
		_from = StartNode;
		// A template can be spawned away from the authored track.
		WorldPosition = PositionAt( _from );
		if ( InitialSpeed != 0 ) SetSpeed( InitialSpeed / MaxSpeed );
		_from.Pass( GameObject );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		if ( !TryReadSpeed( input, parameter, out var fraction ) ) return null;
		return this.Call( nameof( SetSpeed ), new Doo.LiteralExpression { LiteralValue = fraction } );
	}

	internal static bool TryReadSpeed( string input, string parameter, out float fraction )
	{
		switch ( input.ToLowerInvariant() )
		{
			case "startforward": fraction = 1; break;
			case "startbackward": fraction = -1; break;
			case "stop": fraction = 0; break;
			case "setspeed":
				return float.TryParse( parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out fraction ) && float.IsFinite( fraction );
			default: fraction = 0; return false;
		}
		return true;
	}

	public void SetSpeed( float fraction )
	{
		if ( !Networking.IsHost ) return;
		var speed = MaxSpeed * Math.Clamp( fraction, -1, 1 );
		if ( (speed == 0) != (_speed == 0) ) PlaySound( speed != 0 );
		_speed = speed;
	}

	protected override void OnFixedUpdate()
	{
		if ( _speed == 0 || !_from.IsValid() ) return;
		// A switch selects the next segment at the junction. Changing it after
		// departure must not reverse a train already on the previous route.
		var forward = _speed > 0;
		if ( !_to.IsValid() ) _to = _from.NextInDirection( forward );
		else if ( _forward != forward ) (_from, _to) = (_to, _from);
		_forward = forward;
		if ( !_to.IsValid() || _to.Disabled )
		{
			SetSpeed( 0 );
			return;
		}

		var target = PositionAt( _to );
		var step = MathF.Abs( _speed ) * Time.Delta;
		if ( WorldPosition.Distance( target ) > step )
		{
			WorldPosition += (target - WorldPosition).Normal * step;
			return;
		}

		WorldPosition = target;
		_from = _to;
		_to = null;
		_from.Pass( GameObject );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySound( bool moving )
	{
		_sound?.Stop();
		if ( (moving ? MoveSound : StopSound) is { } sound ) _sound = GameObject.PlaySound( sound );
	}

	protected override void OnDestroy() => _sound?.Stop();
}
