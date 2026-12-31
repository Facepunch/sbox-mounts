using System;

namespace Source1.Portals;

/// <summary>A physics prop that unlocks on pickup, including when spawned from a template.</summary>
[Hide]
public sealed class ChamberCore : Component, IMapInput, IMapOutputs
{
	public enum Kind { Curious, Aggressive, Crazy, Silent }

	[Property] public Kind Personality { get; set; }
	[Property] public float DelayBetweenLines { get; set; }
	[Property] public Doo OnMotionEnabled { get; set; }

	bool _pickedUp;
	string[] _lines;
	int _line;
	TimeUntil _next;
	SoundHandle _voice;

	internal static Component Create( MapEntity entity, GameObject instance )
	{
		var core = instance.AddComponent<ChamberCore>();
		core.Personality = (Kind)entity.Integer( "CoreType" );
		core.DelayBetweenLines = entity.Number( "DelayBetweenLines" );
		instance.AddComponent<ChamberCarry>();
		var animation = instance.AddComponent<PropAnimation>();
		animation.Skin = core.Personality == Kind.Silent ? 0 : (int)core.Personality + 1;
		animation.Sequence = "drop";
		animation.DefaultSequence = $"look_{animation.Skin + 1:00}";
		return core;
	}

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnMotionEnabled = output( "OnMotionEnabled", true );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"starttalking" => this.Call( nameof( StartTalking ) ),
		"enablemotion" => this.Call( nameof( EnableMotion ) ),
		_ => PropInputs.Build( this, input )
	};

	public void EnableMotion()
	{
		if ( GetComponent<Rigidbody>() is not { MotionEnabled: false } body ) return;
		body.MotionEnabled = true;
		body.Sleeping = false;
		RunDoo( OnMotionEnabled, c => c.SetArgument( "user", GameObject ) );
	}

	internal void PickedUp()
	{
		EnableMotion();
		GetComponent<PropAnimation>().SetAnimation( "turn" );
		if ( !_pickedUp ) Speak( Personality == Kind.Curious ? 2 : 0 );
		_pickedUp = true;
	}

	public void StartTalking() => Speak( 0 );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Speak( float delay )
	{
		if ( Application.IsDedicatedServer || Application.IsHeadless || Personality == Kind.Silent ) return;
		_voice?.Stop();
		_voice = null;
		_lines ??= Portal.PersonalityCore.FindLines( "portal", Personality switch
		{
			Kind.Curious => "portal.glados_core.curiosity_",
			Kind.Aggressive => "portal.glados_core.aggressive_",
			_ => "portal.glados_core.crazy_"
		} );
		_line = 0;
		_next = delay + DelayBetweenLines;
	}

	protected override void OnUpdate()
	{
		if ( _lines is not { Length: > 0 } ) return;
		if ( _voice.IsValid() && _voice.IsPlaying ) return;
		if ( _voice is not null )
		{
			_voice = null;
			_next = DelayBetweenLines;
		}
		if ( _next > 0 ) return;

		if ( Sounds.Sound( _lines[_line], "portal" ) is { } sound )
			_voice = GameObject.PlaySound( sound );
		_line = (_line + 1) % _lines.Length;
	}

	protected override void OnDisabled()
	{
		_voice?.Stop();
		_lines = null;
	}
}
