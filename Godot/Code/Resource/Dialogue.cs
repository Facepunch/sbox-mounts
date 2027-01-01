using System;
using CrueltySquad.Godot;

namespace CrueltySquad;

public sealed partial class CrueltySquadMount
{
	const string DialogueScript = "Scripts/Dialogue.gdc";
	const string GameScript = "Entities/Game_Manager.gdc";

	Dictionary<string, List<string>> _smallTalk;

	/// <summary>
	/// What a level's civilians with nothing of their own to say come out with: Dialogue.gd's list for its place in
	/// Game_Manager.gd's LEVELS. Empty if the pack has none.
	/// </summary>
	public IReadOnlyList<string> GetSmallTalk( string levelPath )
	{
		lock ( _cacheLock )
		{
			_smallTalk ??= ReadSmallTalk();
			return _smallTalk.GetValueOrDefault( GodotPath.Normalize( levelPath ) ) ?? [];
		}
	}

	Dictionary<string, List<string>> ReadSmallTalk()
	{
		var talk = new Dictionary<string, List<string>>( StringComparer.OrdinalIgnoreCase );
		try
		{
			if ( Pack.Read( DialogueScript ) is not { } dialogue || Pack.Read( GameScript ) is not { } game )
				return talk;

			var levels = new GdScriptFile( game ).List( "LEVELS" ) ?? [];
			var lines = new GdScriptFile( dialogue ).List( "DIALOGUE" ) ?? [];
			for ( var i = 0; i < levels.Count && i < lines.Count; i++ )
				if ( levels[i] is string level && lines[i] is List<object> said )
					talk[GodotPath.Normalize( level )] = said.OfType<string>().ToList();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: the civilians' lines: {e.Message}" );
		}
		return talk;
	}

	/// <summary>
	/// Gives someone placed in a level what they say when they're used (Stupid_Civilian.gd's player_use()): their own
	/// LINES, else one of the level's. Only levels do this; the spawn menu's have nothing to say. The level is still being
	/// built, so <paramref name="go"/> is disabled.
	/// </summary>
	public void AddDialogue( GameObject go, string scenePath, string levelPath, SceneOverrides level )
	{
		if ( go.GetComponent<CrueltySquadNpc>( includeDisabled: true ) is not { } npc || GetNpcInfo( scenePath ) is not { } info )
			return;
		if ( level is not null )
			info = NpcInfo.Read( GodotFiles, scenePath, null, level ) ?? info;
		if ( !info.Talks )
			return;

		var own = info.Lines.Count > 0;
		var lines = own ? info.Lines : GetSmallTalk( levelPath );
		if ( lines.Count == 0 )
			return;

		var talker = go.AddComponent<CrueltySquadTalker>();
		talker.Npc = npc;
		talker.Lines = [.. lines];
		talker.InOrder = own;
		npc.Unfazed = own;
	}
}
