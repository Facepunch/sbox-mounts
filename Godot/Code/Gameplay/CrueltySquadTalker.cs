using System;

namespace CrueltySquad;

/// <summary>
/// Someone in a level with something to say (Stupid_Civilian.gd's player_use()): use them within the game's 5 m and they
/// say it, unless they're dead, out cold or running away. Those with lines of their own go through them in order and
/// stay on the last; the rest have one of the level's, picked when it starts.
/// </summary>
public sealed class CrueltySquadTalker : Component, Component.IPressable
{
	const float Reach = 5 * 39.3701f; // Weapon.tscn's Use_Raycast

	/// <summary>Who's talking, or null for a creature that only stands there.</summary>
	[Property] public CrueltySquadNpc Npc { get; set; }
	[Property] public bool Creature { get; set; }
	[Property] public List<string> Lines { get; set; } = [];
	[Property] public bool InOrder { get; set; }

	int _line;

	protected override void OnStart()
	{
		if ( !InOrder && Lines.Count > 0 )
			_line = Random.Shared.Next( Lines.Count );
	}

	bool IPressable.CanPress( IPressable.Event e ) =>
		Lines.Count > 0 && (Creature || Npc.IsValid() && Npc.CanTalk) && e.Source.IsValid() && e.Source.WorldPosition.Distance( WorldPosition ) < Reach;

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !((IPressable)this).CanPress( e ) )
			return false;

		Say( e.Source.GameObject, Lines[Math.Clamp( _line, 0, Lines.Count - 1 )] );
		if ( InOrder )
			_line = Math.Min( _line + 1, Lines.Count - 1 );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( "Talk", "chat", "", true, this );

	/// <summary>Says <paramref name="line"/> to a player, on their own screen.</summary>
	public void Say( GameObject player, string line ) => CrueltySquadComms.Show( player, line );
}
