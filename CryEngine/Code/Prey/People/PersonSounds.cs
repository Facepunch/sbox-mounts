using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Audio;

namespace Prey;

/// <summary>What's to be heard of someone: their words, their steps and their clothes. Every machine works that out for itself.</summary>
public sealed class PersonSounds : Component
{
	const float Earshot = 40 * Space.Metre;

	Person person;
	SoundSource works, mouth;
	int count = -1;
	float age, stride;
	Move doing;
	bool humming;

	internal static void Add( Person person )
	{
		if ( !Application.IsHeadless && person.GetComponent<PersonSounds>( true ) is null )
			OwnPart.AddTo<PersonSounds>( person.GameObject );
	}

	protected override void OnStart()
	{
		person = GetComponent<Person>();
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { } host || await host.GetSounds() is not { } shelf || !IsValid )
			return;
		(works, mouth) = (new SoundSource( shelf ), new SoundSource( shelf ) { Ceiling = Conversation.Loudest });
	}

	/// <summary>They say something, whatever they were saying.</summary>
	internal void Speak( string sound )
	{
		mouth?.Stop( 0.1f );
		mouth?.Play( sound );
	}

	internal void Hush() => mouth?.Stop( 0.05f );

	protected override void OnUpdate()
	{
		if ( works is null )
			return;
		if ( !person.IsValid() || person.Health <= 0 )
		{
			Silence();
			works.Update();
			mouth.Update();
			return;
		}
		if ( !person.Ready )
			return;
		works.Position = person.Middle;
		mouth.Position = person.WorldPosition + Vector3.Up * person.EyeHeight;
		if ( Sound.Listener.Position.Distance( works.Position ) < Earshot )
		{
			Steps();
			Moves();
			if ( person.IsTaken != humming )
			{
				humming = person.IsTaken;
				works.Play( humming ? "Play_NPC_HumanPossessed_Exist_LP" : "Stop_NPC_HumanPossessed_Exist_LP" );
			}
		}
		works.Update();
		mouth.Update();
	}

	void Steps()
	{
		var shown = person.Shown;
		float from = stride, to = shown.Stride;
		stride = to;
		if ( from == to || person.Speed < 20 )
			return;
		bool Passed( float at ) => from <= to ? at > from && at <= to : at > from || at <= to;
		var heard = person.Assets.Rig.Clip( shown.Gait ) is { } gait ? person.Assets.Rig.Heard.GetValueOrDefault( gait.Name ) : null;
		var steps = heard?.Where( x => x.Sound == "step" ).Select( x => x.At ).ToArray();
		if ( steps is not { Length: > 0 } )
			steps = new[] { 0.03f, 0.52f };
		if ( steps.Any( Passed ) )
		{
			works.Play( "Play_NPC_Steps", person.WorldPosition );
			works.Play( "Play_NPC_Human_Foley_Worksuit_Steps" );
		}
	}

	/// <summary>What their current move sounds like, as far as that has got.</summary>
	void Moves()
	{
		var shown = person.Shown;
		if ( person.ActionCount != count )
			(count, doing, age) = (person.ActionCount, shown.Move, -0.001f);
		if ( shown.Move is not { } move || move != doing )
			return;
		float now = shown.Age, begun = 0;
		var rig = person.Assets.Rig;
		foreach ( var part in move.Clips )
		{
			if ( rig.Clip( part ) is not { } clip )
				continue;
			foreach ( var (at, sound) in rig.Heard.GetValueOrDefault( clip.Name, Array.Empty<(float, string)>() ) )
			{
				float moment = begun + at * clip.Length;
				if ( moment > age && moment <= now )
					works.Play( sound == "step" ? "Play_NPC_Steps" : sound );
			}
			begun += clip.Length;
		}
		age = now;
	}

	protected override void OnDisabled() => Silence();
	protected override void OnDestroy() => Silence();

	void Silence()
	{
		if ( humming )
			works?.Stop( 0.3f );
		humming = false;
		mouth?.Stop( 0.1f );
	}
}
