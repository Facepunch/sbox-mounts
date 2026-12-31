using System;

namespace Source1.Portals;

/// <summary>Timed speech and Hammer events from Portal's compiled choreography.</summary>
[Hide]
public sealed class ChamberScene : Component, IMapInput, IMapOutputs
{
	[Property] public string SceneFile { get; set; }
	[Property] public Doo Started { get; set; }
	[Property] public Doo Completed { get; set; }
	[Property] public Doo Canceled { get; set; }
	[Property] public List<Doo> Triggers { get; set; } = [];

	FaceScene.Event[] _events;
	int _index;
	float _duration;
	TimeSince _elapsed;
	GameObject _user;
	SoundHandle _voice;
	bool _playing;

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		Started = output( "OnStart", true );
		Completed = output( "OnCompletion", true );
		Canceled = output( "OnCanceled", true );
		for ( int i = 1; i <= 5; i++ ) Triggers.Add( output( $"OnTrigger{i}", true ) );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"start" => this.Call( nameof( Begin ), MapInputs.User( hasUser ) ),
		"cancel" => this.Call( nameof( Cancel ) ),
		_ => null
	};

	public void Begin( GameObject user )
	{
		if ( _playing || !Networking.IsHost ) return;
		if ( _events is null )
		{
			if ( Sandbox.Mounting.Directory.Get( "portal" ) is not SourceGameMount mount ) return;
			var scene = mount.FacialScene( SceneFile );
			if ( scene is null ) return;
			_events = scene.Events.Where( e => e.Type is 5 or 9 ).OrderBy( e => e.Start ).ToArray();
			_duration = MathF.Max( scene.Duration, mount.SceneDuration( SceneFile ) );
		}
		_user = user;
		_playing = true;
		_elapsed = 0;
		_index = 0;
		Fire( Started );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_playing ) return;
		while ( _index < _events.Length && _elapsed >= _events[_index].Start )
		{
			var cue = _events[_index++];
			if ( cue.Type == 5 ) Speak( cue.Parameter );
			else if ( int.TryParse( cue.Parameter, out var number ) && number > 0 && number <= Triggers.Count )
				Fire( Triggers[number - 1] );
			if ( !_playing ) return;
		}
		if ( _elapsed < _duration ) return;
		_playing = false;
		Fire( Completed );
	}

	public void Cancel()
	{
		if ( !_playing ) return;
		_playing = false;
		Speak( null );
		Fire( Canceled );
	}

	void Fire( Doo output ) => RunDoo( output, c => c.SetArgument( "user", _user ) );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Speak( string line )
	{
		if ( Application.IsDedicatedServer ) return;
		_voice?.Stop();
		if ( Sounds.Sound( line, "portal" ) is { } sound )
			_voice = Sound.Play( sound, WorldPosition );
	}

	protected override void OnDisabled() => _voice?.Stop();
}
