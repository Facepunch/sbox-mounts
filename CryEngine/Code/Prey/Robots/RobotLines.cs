using System;
using System.Collections.Generic;
using System.Linq;
using Prey.Archives;
using Prey.Audio;
using Prey.Formats;

namespace Prey;

/// <summary>Something a robot may say at some occasion: which recordings, by the game's names for them, and how long before it does so again.</summary>
internal sealed record SpokenRule( Bark Bark, float Cooldown, string[] Sounds );

/// <summary>What the game's robots say, and those of the Typhon that were people, and when. That's in its dialogue files, by what sets a line off. Any thread.</summary>
internal sealed class RobotLines
{
	/// <summary>Speaks for whichever robot has just been put right.</summary>
	const ulong Mended = 13680621263361476009;
	const string MendedFile = "Ark/Dialog/DialogLogic/AI Barks/Operators/OperatorsRepair.xml";

	/// <summary>Those of the Typhon that still have words.</summary>
	static readonly (string Id, ulong Voice, string File)[] typhon =
	{
		("typhon phantom", 13680621263400262208, "Ark/Dialog/DialogLogic/AI Barks/Phantoms/Phantom_AIBarks.xml"),
		("typhon poltergeist", 13680621263402848188, "Ark/Dialog/DialogLogic/AI Barks/Phantoms/Poltergeist_AIBarks.xml"),
	};

	readonly Dictionary<(string Kind, bool Twin), SpokenRule[]> all = new();

	readonly SoundBanks banks;
	readonly Dictionary<string, float> lengths = new();

	/// <summary>How long it takes to say one of them, in seconds. Main thread only.</summary>
	public float LengthOf( string sound )
	{
		if ( !lengths.TryGetValue( sound, out float length ) )
			lengths[sound] = length = banks.LengthOf( sound ) is > 0 and var known ? known : 4;
		return length;
	}

	public RobotLines( GameFiles files, SoundBanks banks )
	{
		this.banks = banks;
		var read = new Dictionary<string, (string Name, float Cooldown, string[] Triggers, ulong[] Lines)[]>( StringComparer.OrdinalIgnoreCase );
		foreach ( var kind in RobotKind.All.Where( x => x.Speaks != 0 ) )
		{
			foreach ( bool twin in kind.SpeaksToo == 0 ? new[] { false } : new[] { false, true } )
			{
				var rules = new List<SpokenRule>();
				foreach ( var (file, of) in kind.IsTurret ? kind.Lines : kind.Lines.Append( (MendedFile, "Operator Repaired") ) )
				{
					if ( !read.TryGetValue( file, out var found ) )
						read[file] = found = Read( files, file );
					foreach ( var (name, cooldown, triggers, lines) in found )
					{
						if ( !name.StartsWith( of, StringComparison.OrdinalIgnoreCase ) || BarkOf( name, triggers ) is not { } bark )
							continue;
						// A file may have others speak as well, and not all that's written was recorded
						ulong voice = file == MendedFile ? Mended : twin ? kind.SpeaksToo : kind.Speaks;
						var sounds = lines.Select( x => $"Play_{voice:X}{x:X}" ).Where( x => banks.Find( x ).Length > 0 ).Distinct().ToArray();
						if ( sounds.Length > 0 )
							rules.Add( new SpokenRule( bark, cooldown, sounds ) );
					}
				}
				all[(kind.Id, twin)] = rules.ToArray();
			}
		}
		foreach ( var (id, voice, file) in typhon )
		{
			var rules = new List<SpokenRule>();
			foreach ( var (name, cooldown, triggers, lines) in Read( files, file ) )
			{
				var sounds = lines.Select( x => $"Play_{voice:X}{x:X}" ).Where( x => banks.Find( x ).Length > 0 ).Distinct().ToArray();
				if ( sounds.Length > 0 && BarkOf( name, triggers ) is { } bark )
					rules.Add( new SpokenRule( bark, cooldown, sounds ) );
			}
			all[(id, false)] = rules.ToArray();
		}
	}

	/// <summary>The same for one of the Typhon.</summary>
	/// <param name="who">Which of them it speaks as.</param>
	public IEnumerable<SpokenRule> For( string who, Bark bark ) => all.GetValueOrDefault( ($"typhon {who}", false), Array.Empty<SpokenRule>() ).Where( x => x.Bark == bark );

	public IEnumerable<SpokenRule> For( RobotKind kind, bool twin, Bark bark )
		=> all.GetValueOrDefault( (kind.Id, twin && kind.SpeaksToo != 0), Array.Empty<SpokenRule>() ).Where( x => x.Bark == bark );

	static Bark? BarkOf( string name, string[] triggers )
	{
		bool Named( string part ) => name.Contains( part, StringComparison.OrdinalIgnoreCase );
		foreach ( var trigger in triggers )
		{
			switch ( trigger )
			{
				case "onGainedAttentionOnTarget": return Named( "Busted" ) ? Bark.Notice : Bark.Suspicious;
				case "onNewTarget" or "onNewTargetPlayer" or "onWakeUpFromDormant": return Bark.Notice;
				case "whileSearching" or "onHuntContinue": return Named( "Early Game" ) ? null : Bark.Search;
				case "onHuntGaveUp": return Bark.GaveUp;
				case "onAttack": return Bark.Taunt;
				case "onLostTarget": return Bark.Lost;
				case "onTargetDead": return Bark.Killed;
				case "onTakeDamage": return Bark.Hurt;
				case "onDeath" or "onDestroyed": return Bark.Death;
				case "whileWandering" or "whilePatrolling" or "onPlayerLoiter": return Bark.Wander;
				case "onPlayerApproach" or "onPlayerApproachNear" or "onNewFriendlyTarget" or "onNewFriendlyTargetPlayer": return Bark.Approach;
				case "onBumpedPlayerTouch": return Bark.Bump;
				case "onUsed": return Named( "ClickMe" ) || Named( "OnUse" ) ? Bark.Chat : Named( "Healthy" ) || Named( "All Good" ) || Named( "Full Psi" ) ? Bark.Fine : Bark.ScanStart;
				case "onConversationTrigger": return Bark.ScanDone;
				case "onDiagnoseFail": return Bark.ScanFail;
				case "onOperatorCharge": return Bark.Charge;
				case "onRepaired": return Bark.Repaired;
				case "onDeploy": return Bark.Deploy;
				case "onFallen": return Bark.Fallen;
				case "onFallenSpazComplete": return Bark.FallenDone;
				case "onTechnoControlled": return Bark.Taken;
				case "onCarried": return Bark.Carried;
			}
		}
		return null;
	}

	internal static (string Name, float Cooldown, string[] Triggers, ulong[] Lines)[] Read( GameFiles files, string path )
	{
		try
		{
			if ( files.Read( path ) is not { } data )
				return Array.Empty<(string, float, string[], ulong[])>();
			var root = CryXml.Read( data );
			var sets = new Dictionary<string, ulong[]>();
			foreach ( var set in root.Children.Where( x => x.Tag == "ResponseSet" && x["id"] is not null ) )
				sets[set["id"]] = set.Children.Select( x => ulong.TryParse( x["dialog"], out ulong line ) ? line : 0 ).Where( x => x != 0 ).ToArray();
			return root.Children.Where( x => x.Tag == "ResponseRule" ).Select( x => (
				(x["name"] ?? "").Trim(), x.Number( "cooldown", 0 ),
				// What sets it off is a word among numbers
				x.Child( "Criteria" )?.Children.Select( y => y["value"] ).Where( y => !string.IsNullOrEmpty( y ) && char.IsLetter( y[0] ) ).ToArray() ?? Array.Empty<string>(),
				sets.GetValueOrDefault( x["response"] ?? "", Array.Empty<ulong>() )) ).ToArray();
		}
		catch ( Exception )
		{
			// It has nothing to say, then
			return Array.Empty<(string, float, string[], ulong[])>();
		}
	}

	/// <summary>Everyone there's a bank of recordings for.</summary>
	public static IEnumerable<ulong> Voices => RobotKind.All.SelectMany( x => new[] { x.Speaks, x.SpeaksToo } ).Append( Mended ).Concat( typhon.Select( x => x.Voice ) ).Where( x => x != 0 ).Distinct();
}
