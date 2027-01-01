using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Audio;

namespace Prey;

/// <summary>What's to be heard of a Typhon. Every machine works that out for itself, from what it sees it do.</summary>
public sealed class TyphonSounds : Component
{
	/// <summary>Further off than this there's nothing to hear of it.</summary>
	const float Earshot = 70 * Space.Metre;

	Typhon npc;
	Voice voice;
	SoundSource source, mouth;
	TyphonMood mood;
	string disguise;
	bool living, noticed, hit, dead;
	Move doing;
	int count = -1;
	float age, stride, idle;
	int steps;
	TimeSince lastStep;
	TimeUntil next;

	/// <summary>When it can cry out again.</summary>
	TimeUntil quiet;

	internal static void Add( Typhon npc )
	{
		if ( !Application.IsHeadless && Voice.Of( npc.Kind ) is not null && npc.GetComponent<TyphonSounds>( true ) is null )
			OwnPart.AddTo<TyphonSounds>( npc.GameObject );
	}

	protected override void OnStart()
	{
		npc = GetComponent<Typhon>();
		if ( !npc.IsValid() )
			return;
		voice = Voice.Of( npc.Kind );
		next = Game.Random.Float( 1, 6 );
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is { } host && await host.GetSounds() is { } shelf && IsValid )
			(source, mouth) = (new SoundSource( shelf ) { Unwanted = voice.Without }, new SoundSource( shelf ) { Ceiling = Conversation.Loudest });
	}

	/// <summary>It says something, whatever it was saying.</summary>
	internal void Speak( string words )
	{
		if ( mouth is null || dead || Sound.Listener.Position.Distance( npc.Middle ) > Earshot )
			return;
		mouth.Stop( 0.1f );
		mouth.Play( words );
	}

	/// <summary>It's hurt.</summary>
	internal void Hurt()
	{
		if ( source is null || !quiet )
			return;
		quiet = 0.7f;
		source.Play( voice.Hurt );
	}

	/// <summary>Has it make a sound for something that isn't a move.</summary>
	internal void Say( string sound ) => source?.Play( sound );

	/// <summary>Ends one that would go on.</summary>
	internal void Hush( string sound ) => source?.End( sound );

	/// <summary>What it passes itself off as jerks.</summary>
	internal void Twitch()
	{
		if ( living )
			source?.Play( voice.Restless );
	}

	/// <summary>It dies. What's heard of that stays where it was.</summary>
	internal void Die()
	{
		dead = true;
		if ( source is null )
			return;
		source.Stop( 0.4f );
		mouth.Stop( 0.15f );
		living = false;
		TyphonSpot.Leave( Scene, npc.Middle, voice.Dying, voice.Body );
	}

	protected override void OnUpdate()
	{
		if ( source is null )
			return;
		if ( !npc.IsValid() )
		{
			// Only what's left of it is here
			if ( living || !dead )
				source.Stop( 0.5f );
			(living, dead) = (false, true);
			source.Update();
			return;
		}
		if ( !npc.Ready )
			return;

		source.Position = mouth.Position = npc.Middle;
		mouth.Update();
		bool near = Sound.Listener.Position.Distance( source.Position ) < Earshot;
		if ( dead || npc.Dying || !near )
		{
			if ( living && !near )
				source.Stop( 0.5f );
			living &= near;
			// Its death has sounds in the animation as well
			if ( near )
				Moves();
			source.Update();
			return;
		}

		if ( npc.Disguise != disguise )
		{
			disguise = npc.Disguise;
			source.Stop( 0.3f );
			living = false;
		}
		if ( !living )
		{
			living = true;
			mood = TyphonMood.Idle;
			if ( disguise is not null )
				source.Play( "Play_Mimic_Hide_LP" );
			else
				Play( voice.Living );
		}
		if ( disguise is not null )
		{
			source.Update();
			return;
		}

		if ( npc.Mood != mood )
			Change( npc.Mood );
		Moves();
		Goes();
		source.Update();
	}

	void Play( IEnumerable<string> names )
	{
		foreach ( var name in names )
			source.Play( name );
	}

	void Change( TyphonMood to )
	{
		var from = mood;
		mood = to;
		if ( from == TyphonMood.Idle && to == TyphonMood.Combat && !noticed )
		{
			noticed = true;
			Play( voice.Notice );
			// It has said enough for now
			Play( voice.Combat.Where( x => !x.Contains( "_Vox_Enter_" ) ) );
		}
		else
		{
			noticed = to != TyphonMood.Idle && noticed;
			Play( to switch { TyphonMood.Combat => voice.Combat, TyphonMood.Search => voice.Search, _ => voice.Idle } );
		}

		if ( to == TyphonMood.Combat )
			source.Play( voice.Chasing );
		else if ( from == TyphonMood.Combat )
			source.End( voice.Chasing );
	}

	/// <summary>What its current move sounds like, as far as that has got.</summary>
	void Moves()
	{
		if ( npc.ActionCount != count || npc.Shown?.Move != doing )
		{
			// It didn't get to what it was working up to
			if ( doing is { Hits.Length: > 0 } && !hit )
			{
				foreach ( var extra in voice.Moves.Where( x => x.Move == doing.Name ) )
					source.End( extra.Sound );
			}
			doing = npc.Shown?.Move;
			count = npc.ActionCount;
			age = -0.001f;
			hit = false;
		}
		if ( npc.Shown is not { } shown || shown.Move is not { } move )
			return;

		float now = shown.Age, begins = 0;
		var rig = npc.Assets.Rig;
		foreach ( var part in move.Clips )
		{
			if ( rig.Clip( part ) is not { } clip )
				continue;
			foreach ( var (at, sound) in rig.Heard.GetValueOrDefault( clip.Name, Array.Empty<(float, string)>() ) )
			{
				float moment = begins + at * clip.Length;
				if ( moment > age && moment <= now )
					source.Play( sound == "step" ? voice.Step : sound );
			}
			begins += clip.Length;
		}

		foreach ( var extra in voice.Moves )
		{
			if ( extra.Move != move.Name )
				continue;
			if ( extra.At >= 0 ? extra.At > age && extra.At <= now : !hit && move.Hits.Length > 0 && now >= shown.LastBegins + move.Hits[0] )
				source.Play( extra.Sound );
		}
		hit |= move.Hits.Length > 0 && now >= shown.LastBegins + move.Hits[0];
		age = now;
	}

	/// <summary>Its steps, and what it lets out now and then.</summary>
	void Goes()
	{
		var shown = npc.Shown;
		var rig = npc.Assets.Rig;
		bool moving = npc.Speed > 20;
		if ( shown.Move is null )
		{
			bool still = shown.Gait == rig.Rig.Idle;
			float from = still ? idle : stride, to = still ? shown.IdlePhase : shown.Stride;
			bool stepped = false;
			// Its feet come down when they do, and not when the animation would have them
			var legs = npc.GetComponent<TyphonLegs>();
			bool walks = legs.IsValid() && legs.Going;
			if ( walks && legs.Steps != steps && lastStep > 0.09f )
			{
				(steps, lastStep) = (legs.Steps, 0);
				if ( !still )
					source.Play( voice.Step );
			}
			foreach ( var (at, sound) in rig.Clip( shown.Gait ) is { } clip ? rig.Heard.GetValueOrDefault( clip.Name, Array.Empty<(float, string)>() ) : Array.Empty<(float, string)>() )
			{
				stepped |= sound == "step";
				if ( Passed( from, to, at ) && !(walks && sound == "step") )
					source.Play( sound == "step" ? voice.Step : sound );
			}
			// Some of them say nothing of the feet: one goes down as each half of the way begins, or thereabouts
			if ( !stepped && !walks && !still && voice.Step is not null && npc.Kind.Gait == Gait.Ground && (Passed( from, to, 0.13f ) || Passed( from, to, 0.62f )) )
				source.Play( voice.Step );
		}
		(idle, stride) = (shown.IdlePhase, shown.Stride);

		if ( !next )
			return;
		next = voice.Every * Game.Random.Float( 0.7f, 1.5f );
		source.Play( moving ? voice.Moving : voice.Restless );
	}

	static bool Passed( float from, float to, float at ) => from <= to ? at > from && at <= to : at > from || at <= to;

	protected override void OnDisabled() => Silence();
	protected override void OnDestroy() => Silence();

	void Silence()
	{
		source?.Stop( 0.15f );
		mouth?.Stop( 0.15f );
		living = false;
	}
}

/// <summary>Sounds from a place, or from something that isn't a Typhon, such as what one fires.</summary>
public sealed class TyphonSpot : Component
{
	string[] sounds;
	string later;
	bool alone;
	TimeSince age;
	SoundSource source;
	float loudness = 1, ceiling = float.MaxValue;

	/// <summary>Has something make a sound for as long as it's there. On every machine.</summary>
	internal static void Put( GameObject on, string sound, float loudness = 1 )
	{
		if ( Application.IsHeadless || string.IsNullOrEmpty( sound ) )
			return;
		var spot = on.AddComponent<TyphonSpot>( false );
		(spot.sounds, spot.loudness) = (sound.Split( ',' ), loudness);
		spot.Enabled = true;
	}

	/// <summary>Leaves sounds behind that outlast what made them. Only on this machine.</summary>
	/// <param name="ceiling">Nothing of it gets louder than this by itself, of 1.</param>
	internal static void Leave( Scene scene, Vector3 at, string[] sounds, string later = null, float ceiling = float.MaxValue )
	{
		if ( Application.IsHeadless || sounds.Length == 0 )
			return;
		var go = scene.CreateObject( true );
		go.Name = "Typhon sound";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = at;
		var spot = go.AddComponent<TyphonSpot>( false );
		(spot.sounds, spot.later, spot.alone, spot.ceiling) = (sounds, later, true, ceiling);
		spot.Enabled = true;
	}

	protected override void OnStart()
	{
		age = 0;
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { } host || await host.GetSounds() is not { } shelf || !IsValid || sounds is null )
			return;
		source = new SoundSource( shelf ) { Position = WorldPosition, Loudness = loudness, Ceiling = ceiling };
		foreach ( var sound in sounds )
			source.Play( sound );
	}

	protected override void OnUpdate()
	{
		if ( source is not null )
		{
			source.Position = WorldPosition;
			if ( later is not null && age > 0.8f )
			{
				source.Play( later );
				later = null;
			}
			source.Update();
		}
		// Nothing of it is meant to go on for long
		if ( alone && (age > 20 || age > 2 && later is null && source?.Active != true) )
			DestroyGameObject();
	}

	protected override void OnDisabled() => source?.Stop( 0.12f );
}
