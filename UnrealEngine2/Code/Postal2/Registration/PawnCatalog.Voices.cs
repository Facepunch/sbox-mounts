using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Npcs;

partial class PawnCatalog
{
	readonly record struct VoiceGroup( string[] Paths, MountedPawn.VoiceLine[] Lines );
	static readonly string[] VoiceGroups = ["lGotHit", "lScreaming", "lWhatThe", "lChampPhotoReaction",
		"lSignPetition", "lApologize", "lDontSignPetition", "lPetitionBother", "lGettingPissedOn", "lAboutToPuke", "lBodyFunctions", "lGreetingQuestions", "lRespondToGreeting", "lRespondToGreetingResponse", "lGenericAnswer", "lCallCat", "lHateCat", "lGenericQuestion", "lGenericFollowup", "lStartAttackingAnimal", "lLaughing", "lDefiant", "lDecideToFight", "lScreamingOnFire", "lCop_Freeze1", "lCop_PutDownWeapon1", "lCop_SomeoneDisobeyed", "lCop_NoticeGasPouring", "lSomethingIsGross", "lCarnageOccurred", "lKickDead", "lHmm", "lAfterEating", "lSeesEnemy", "lLynchMob", "lHotGreeting", "lHotGreetingQuestions", "lRespondToHotGreeting", "lCop_UnderArrest", "lCop_HoldStill", "lCop_Miranda", "lWatchingCrazy", "lBegForLife", "lCrying", "lBegForLifeMin", "lFrightenedApology", "lTrashTalk", "lSnickering", "lKillingOverThere", "lShootingOverThere", "lCop_GoingToInvestigate", "lRatOut", "lThanks", "lCop_PutAwayDick1", "lSneezing", "lPleasureResponse", "lGreeting", "lCellPhoneTalk", "lNoticeDickOut", "lCleanShot", "lGetDown", "lApplauding", "lGetMad", "lOutOfBreath", "lGettingShocked", "lDying", "lInvadesHome", "lWhileFighting", "lSpitting", "lSomeoneOnFire", "lThatsGreat", "lGetBumped"];

	VoiceGroup[] Voice( string dialog, BaseFileSystem files, GameMount mount, Dictionary<string, VoiceGroup[]> cache )
	{
		if ( cache.TryGetValue( dialog, out var result ) ) return result;
		if ( !entries.TryGetValue( dialog, out var entry ) || dialog == "Postal2Game/P2Dialog" )
			return Array.ConvertAll( VoiceGroups, _ => new VoiceGroup( [], [] ) );
		var inherited = Voice( entry.Parent, files, mount, cache );
		using var stream = files.OpenRead( entry.File );
		var source = entry.Package.ClassText( stream, entry.Export );
		var groups = new List<string>[VoiceGroups.Length];
		// FillInLines declares the sound lists with Clear and AddTo calls instead of class defaults.
		var text = source.AsSpan();
		while ( !text.IsEmpty )
		{
			var word = NextToken( ref text );
			bool clear = word.Equals( "Clear", StringComparison.OrdinalIgnoreCase );
			if ( !clear && !word.Equals( "AddTo", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !NextToken( ref text ).SequenceEqual( "(" ) ) continue;
			var list = NextToken( ref text );
			int group = 0;
			while ( group < VoiceGroups.Length && !list.Equals( VoiceGroups[group], StringComparison.OrdinalIgnoreCase ) ) group++;
			if ( group == VoiceGroups.Length ) continue;
			ref var sounds = ref groups[group];
			if ( clear ) { sounds = []; continue; }
			if ( !NextToken( ref text ).SequenceEqual( "," ) ) continue;
			var literal = NextToken( ref text );
			if ( literal.Length <= 2 || literal[0] != '"' || literal[^1] != '"' ) continue;
			var path = mount.AssetUri( entry.Package, "sounds", literal[1..^1].ToString().Replace( '.', '/' ), "vsnd" );
			if ( mount.GetByPath( path ) is not null ) (sounds ??= [.. inherited[group].Paths]).Add( path );
		}
		result = [.. inherited];
		for ( int i = 0; i < groups.Length; i++ )
		{
			if ( groups[i] is not { } sounds ) continue;
			var paths = sounds.ToArray();
			// Pain and panic play immediately. Dialogue schedules wait for the chosen recording.
			result[i] = new( paths, VoiceGroups[i] is "lGotHit" or "lScreaming" or "lCallCat" or "lHateCat" or "lStartAttackingAnimal" or "lDecideToFight" or "lScreamingOnFire" or "lKickDead" or "lGetMad" or "lInvadesHome" ? null : Array.ConvertAll( paths, path => new MountedPawn.VoiceLine( path, mount.ReadSoundDuration( path ) ) ) );
		}
		return cache[dialog] = result;
	}

	static ReadOnlySpan<char> NextToken( ref ReadOnlySpan<char> text )
	{
		while ( !(text = text.TrimStart()).IsEmpty )
		{
			if ( text.StartsWith( "//" ) )
			{
				int end = text.IndexOfAny( '\r', '\n' );
				text = end < 0 ? default : text[end..];
				continue;
			}
			if ( text.StartsWith( "/*" ) )
			{
				int end = text[2..].IndexOf( "*/" );
				text = end < 0 ? default : text[(end + 4)..];
				continue;
			}

			int length = 1;
			if ( text[0] is '"' or '\'' )
			{
				while ( length < text.Length )
				{
					char ch = text[length++];
					if ( ch == text[0] ) break;
					if ( ch == '\\' && length < text.Length ) length++;
				}
			}
			else if ( char.IsLetterOrDigit( text[0] ) || text[0] == '_' )
				while ( length < text.Length && (char.IsLetterOrDigit( text[length] ) || text[length] == '_') ) length++;
			var token = text[..length];
			text = text[length..];
			return token;
		}
		return default;
	}
}
