using System;

namespace Source1;

/// <summary>Runs a scripted_sequence on animated map furniture and forwards its embedded Hammer events.</summary>
[Hide]
public sealed class MapScriptedSequence : Component, IMapInput, IMapOutputs
{
	[Property] public PropAnimation Actor { get; set; }
	[Property] public string Sequence { get; set; }
	[Property] public string PostSequence { get; set; }
	[Property] public Doo OnBeginSequence { get; set; }
	[Property] public Doo OnEndSequence { get; set; }
	[Property] public List<Doo> ScriptEvents { get; set; } = [];

	readonly Queue<(float Time, Doo Output)> _events = new();
	TimeSince _started;
	float _duration;

	void IMapOutputs.Wire( Func<string, bool, Doo> output )
	{
		OnBeginSequence = output( "OnBeginSequence", true );
		OnEndSequence = output( "OnEndSequence", true );
		for ( int i = 1; i <= 8; ++i ) ScriptEvents.Add( output( $"OnScriptEvent{i:D2}", true ) );
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"beginsequence" => this.Call( nameof( Begin ) ),
		"cancelsequence" => this.Call( nameof( Cancel ) ),
		_ => null
	};

	public void Begin()
	{
		if ( !Networking.IsHost || !Actor.IsValid() ) return;
		var model = Actor.GetComponent<SkinnedModelRenderer>( true )?.Model;
		if ( !model.IsValid() || ModelSequences.Of( model ).Get( Sequence ) is not { } animation
			|| !model.AnimationClips().TryGetValue( animation.Name, out var clip ) ) return;

		Actor.SetAnimation( Sequence );
		_started = 0;
		_duration = clip.Duration;
		_events.Clear();
		foreach ( var e in animation.Events.OrderBy( x => x.Cycle ) )
		{
			if ( e.Id != AnimEvents.ScriptFireEvent || !int.TryParse( e.Options, out var index ) ) continue;
			if ( index > 0 && index <= ScriptEvents.Count && ScriptEvents[index - 1] is { } output )
				_events.Enqueue( (e.Cycle * _duration, output) );
		}
		Fire( OnBeginSequence );
	}

	public void Cancel()
	{
		_events.Clear();
		_duration = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( _duration <= 0 ) return;
		if ( !Actor.IsValid() || Actor.Sequence != Sequence )
		{
			Cancel();
			return;
		}

		while ( _events.TryPeek( out var next ) && _started >= next.Time )
			Fire( _events.Dequeue().Output );
		if ( _duration <= 0 || _started < _duration ) return;
		Cancel();
		if ( !string.IsNullOrEmpty( PostSequence ) ) Actor.SetAnimation( PostSequence );
		Fire( OnEndSequence );
	}

	void Fire( Doo output )
	{
		if ( output is not null ) RunDoo( output, c => c.SetArgument( "user", Actor.GameObject ) );
	}
}
