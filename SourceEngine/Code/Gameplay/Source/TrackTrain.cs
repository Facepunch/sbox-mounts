using System;
using System.Globalization;

namespace Source1;

[Hide]
public sealed class TrackNode : Component, IMapInput
{
	[Property] public TrackNode Next { get; set; }
	[Property] public TrackNode Previous { get; set; }
	[Property] public bool Disabled { get; set; }
	[Property] public Doo OnPass { get; set; }

	public void SetDisabled( bool disabled ) => Disabled = disabled;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"enablepath" => this.Call( nameof( SetDisabled ), new Doo.LiteralExpression { LiteralValue = false } ),
		"disablepath" => this.Call( nameof( SetDisabled ), new Doo.LiteralExpression { LiteralValue = true } ),
		_ => null
	};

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
	float _speed;
	SoundHandle _sound;

	internal Vector3 PositionAt( TrackNode node ) => node.WorldPosition + Vector3.Up * Height;

	protected override void OnStart()
	{
		if ( !Networking.IsHost || !StartNode.IsValid() ) return;
		_from = StartNode;
		if ( InitialSpeed != 0 ) SetSpeed( InitialSpeed / MaxSpeed );
		_from.Pass( GameObject );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		float fraction;
		switch ( input.ToLowerInvariant() )
		{
			case "startforward": fraction = 1; break;
			case "startbackward": fraction = -1; break;
			case "stop": fraction = 0; break;
			case "setspeed":
				if ( !float.TryParse( parameter, NumberStyles.Float, CultureInfo.InvariantCulture, out fraction ) || !float.IsFinite( fraction ) ) return null;
				break;
			default: return null;
		}
		return this.Call( nameof( SetSpeed ), new Doo.LiteralExpression { LiteralValue = fraction } );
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
		var next = _speed > 0 ? _from.Next : _from.Previous;
		if ( _to.IsValid() && _to != next ) (_from, _to) = (_to, _from);
		else _to = next;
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
