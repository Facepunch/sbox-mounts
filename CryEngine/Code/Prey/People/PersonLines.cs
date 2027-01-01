using System;
using System.Collections.Generic;
using System.Linq;
using Prey.Archives;
using Prey.Audio;

namespace Prey;

/// <summary>Something people say at some occasion, and to whom or about what if that matters.</summary>
internal sealed record PersonRule( Bark Bark, string About, float Cooldown, string[] Sounds );

/// <summary>What the station's people say and when, by the game's dialogue files. Main thread only, once it's there.</summary>
internal sealed class PersonLines
{
	const string Folder = "Ark/Dialog/DialogLogic/";

	/// <summary>What anyone may say, and what only those with a mind of their own do.</summary>
	static readonly string[] common = { "AI Barks/Humans/GenericHumans_AIBarks", "AI Barks/Humans/Humans_AIReactions" };
	static readonly string[] special =
	{
		"Commader Dahl/Dahl_AIReactions", "Igwe/Igwe_AIReactions", "Mikhaila/Mikhaila_AIReactions", "SarahElazar/Sarah_AIReactions",
		"Alex/Alex_AIReactions", "Pyschotronics/AaronIngram_AIReactions", "The Cook/TheCook_AIReactions",
	};
	const string taken = "AI Barks/CorruptedHumans/CorruptedHumans";

	/// <summary>What some of them have to tell, to whoever asks or stays around.</summary>
	static readonly Dictionary<string, string[]> stories = new()
	{
		["alexkarl"] = new[] { "Alex/Alex_SimulationLabGameStart", "Bridge/JanuaryAlexBridgeFinale" },
		["mikhailailyushin"] = new[] { "Mikhaila/MikhailaIlyushin_MorgansOffice", "Mikhaila/MikhailaIlyushin_PowerPlant" },
		["dayoigwe"] = new[] { "Igwe/Igwe_MorgansOffice", "Igwe/Igwe_CargoBay" },
		["sarahelazar"] = new[] { "CargoBay/Sarah_Elazar" },
		["waltherdahl"] = new[] { "ShuttleBay/FinalEscapeWithDahl" },
		["lukagolubkin"] = new[] { "CrewQuarters/Luka_CrewKitchen" },
		["aaroningram"] = new[] { "Pyschotronics/TrappedVolunteer" },
		["austincool"] = new[] { "CargoBay/Austin_Cool" },
		["darcymaddox"] = new[] { "CargoBay/Dwayne Maddox" },
		["kevinhague"] = new[] { "CargoBay/Kevin_Brooks" },
		["samhertz"] = new[] { "CargoBay/Sam_Hertz" },
		["tamikohayashi"] = new[] { "CargoBay/TamikoHayashi" },
		["alfredrose"] = new[] { "CargoBay/Alfred_Rose" },
	};

	/// <summary>Those have to do with what isn't going on.</summary>
	static readonly string[] elsewhere = { "Mourn", "Dahl", "Apex", "Destruct", "Nullwave Path 0", "Killed", "Defeat", "Freezer", "Hope", "Regulat", "Mancus", "Skillet", "Mimic Waiting" };

	readonly Dictionary<string, (string Name, float Cooldown, string[] Triggers, ulong[] Lines)[]> read = new();
	readonly Dictionary<(string Id, bool Controlled), PersonRule[]> all = new();
	readonly Dictionary<string, float> lengths = new();
	readonly SoundBanks banks;

	/// <summary>Everyone there's a bank of recordings for.</summary>
	public static readonly ulong[] Voices =
	{
		13680621263353094521, 13680621263353786169, 13680621263353786198, 13680621263365953228, 13680621263353786218, 13680621263353786228, 13680621263353786238, 4349723564911543122,
		13680621263353091230, 13680621263361472262, 13680621263361472472, 13680621263361472617, 13680621263361473294, 13680621263361473654, 13680621263391698760,
		13680621263358694693, 13680621263358695499, 13680621263377201655, 13680621263353786377, 13680621263358634988,
	};

	public PersonLines( GameFiles files, SoundBanks banks )
	{
		this.banks = banks;
		foreach ( var file in common.Concat( special ).Append( taken ).Concat( stories.Values.SelectMany( x => x ) ) )
			read[file] = RobotLines.Read( files, $"{Folder}{file}.xml" );
	}

	/// <summary>How long it takes to say one of them, in seconds.</summary>
	public float LengthOf( string sound )
	{
		if ( !lengths.TryGetValue( sound, out float length ) )
			lengths[sound] = length = banks.LengthOf( sound ) is > 0 and var known ? known : 4;
		return length;
	}

	/// <summary>What someone has to say to that, of what suits best.</summary>
	/// <param name="about">Whom it's about, from the plainest word for them to the most exact one.</param>
	public PersonRule[] For( PersonKind person, bool controlled, Bark bark, params string[] about )
	{
		if ( !all.TryGetValue( (person.Id, controlled), out var rules ) )
			all[(person.Id, controlled)] = rules = Gather( person, controlled );
		var able = rules.Where( x => x.Bark == bark && (x.About is null || about.Contains( x.About )) ).ToArray();
		if ( able.Length == 0 )
			return able;
		int best = able.Max( x => Array.IndexOf( about, x.About ) );
		return able.Where( x => Array.IndexOf( about, x.About ) == best ).ToArray();
	}

	PersonRule[] Gather( PersonKind person, bool controlled )
	{
		IEnumerable<PersonRule> From( IEnumerable<string> files, bool story )
		{
			foreach ( var (name, cooldown, triggers, lines) in files.SelectMany( x => read[x] ) )
			{
				if ( story && elsewhere.Any( x => name.Contains( x, StringComparison.OrdinalIgnoreCase ) ) || BarkOf( name, triggers, story ) is not { } bark )
					continue;
				// Only what this voice has recorded is theirs to say
				var sounds = lines.Select( x => $"Play_{person.Voice:X}{x:X}" ).Where( x => banks.Find( x ).Length > 0 ).Distinct().ToArray();
				if ( sounds.Length > 0 )
					yield return new PersonRule( bark, AboutOf( name, person.IsWoman ), cooldown, sounds );
			}
		}

		if ( controlled )
		{
			// They still cry out as anyone does
			return From( new[] { taken }, false ).Concat( From( common, false ).Where( x => x.Bark is Bark.Hurt or Bark.Death or Bark.Shocked or Bark.Stuck or Bark.Burned ) ).ToArray();
		}
		var own = From( special, false ).Concat( stories.TryGetValue( person.Id, out var told ) ? From( told, true ) : Array.Empty<PersonRule>() ).ToArray();
		var spoken = own.Select( x => x.Bark ).ToHashSet();
		return own.Concat( From( common, false ).Where( x => !spoken.Contains( x.Bark ) ) ).ToArray();
	}

	static string AboutOf( string name, bool woman )
	{
		foreach ( var one in new[] { "Mimic", "Phantom", "Nightmare", "Robot", "Player", "Alien" } )
		{
			if ( name.Contains( "Attacking", StringComparison.OrdinalIgnoreCase ) && name.Contains( one, StringComparison.OrdinalIgnoreCase ) )
				return one;
		}
		return name.Contains( "Lost Target Player", StringComparison.OrdinalIgnoreCase ) ? name.Contains( "Female", StringComparison.OrdinalIgnoreCase ) ? "Woman" : "Man" : null;
	}

	static Bark? BarkOf( string name, string[] triggers, bool story )
	{
		bool Named( string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );
		foreach ( var trigger in triggers )
		{
			if ( story )
			{
				if ( trigger is "onUsed" )
					return Bark.Chat;
				if ( trigger is "onPlayerLoiter" )
					return Bark.Wander;
				continue;
			}
			switch ( trigger )
			{
				case "onGainedAttentionOnTarget": return Named( "Busted" ) ? Bark.Notice : Bark.Suspicious;
				case "onNewTarget": return Bark.Notice;
				case "whileSearching": return Bark.Search;
				case "onHuntGaveUp" or "onLostAttentionOnTarget": return Bark.GaveUp;
				case "onAttack": return Named( "Explode" ) ? Bark.Charge : Bark.Taunt;
				case "onLostTarget": return Bark.Lost;
				case "onTargetDead" or "onDefeatedPlayer": return Bark.Killed;
				case "whileWandering" or "whilePatrolling": return Bark.Wander;
				case "onPlayerApproachNear" or "onCorruptHumanApproachSlow": return Bark.Approach;
				case "onBumpedPlayerRanged" or "onNpcBumpSignal": return Bark.Bump;
				case "onConversationTrigger": return Named( "ClickMe" ) ? Bark.Chat : Named( "Loiter" ) ? Bark.Wander : Named( "Combat Over" ) ? Bark.Killed : Named( "Hit With" ) ? Bark.Bump : null;
				case "onNpcFlee": return Bark.Flee;
				case "onPlayerUsePower": return Bark.Power;
				case "onNightmareArrived": return Bark.Nightmare;
				case "onTakeDamage": return Bark.Hurt;
				case "onDeath": return Bark.Death;
				case "onNpcKOdByTazer": return Bark.Shocked;
				case "onNpcGlood": return Bark.Stuck;
				case "onNpcFireLaserSinged": return Bark.Burned;
				case "onNpcFearHit": return Bark.Frightened;
				case "onNpcNullWaveHit": return Bark.Dazed;
				case "onNpcEmpHit": return Bark.Jammed;
				case "onNpcLiftStartHit": return Bark.Lifted;
				case "onNpcTelepathMindControlled": return Bark.Taken;
				case "onNpcGrabbedByMimic": return Bark.Grabbed;
			}
		}
		return null;
	}
}
