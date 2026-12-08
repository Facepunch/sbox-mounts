using System;
using System.Text;

namespace Doom.Wad;

internal sealed partial class Dehacked
{
	// Patch thing numbers and sprite numbers are separate indices.
	private static readonly int[] PickupIds = [2007, 2048, 2010, 2046, 2047, 17, 2008, 2049, 8, 2006, 2002, 2005, 2003, 2004, 2001, 82];
	private static readonly string[] ItemSprites = ["CLIP", "AMMO", "ROCK", "BROK", "CELL", "CELP", "SHEL", "SBOX", "BPAK", "BFUG", "MGUN", "CSAW", "LAUN", "PLAS", "SHOT", "SGN2",
		"COLU", "SMT2", "GOR1", "POL2", "POL5", "POL4", "POL3", "POL1", "POL6", "GOR2", "GOR3", "GOR4", "GOR5", "SMIT",
		"COL1", "COL2", "COL3", "COL4", "CAND", "CBRA", "COL6", "TRE1", "TRE2", "ELEC", "CEYE", "FSKU", "COL5",
		"TBLU", "TGRN", "TRED", "SMBT", "SMGT", "SMRT", "HDB1", "HDB2", "HDB3", "HDB4", "HDB5", "HDB6", "POB1", "POB2", "BRS1", "TLMP", "TLP2"];
	private readonly Dictionary<int, int> actors = [];
	private readonly Dictionary<int, int> readyStates = [];
	internal string ReadySprite( int weapon ) => readyStates.TryGetValue( weapon, out int state ) && frames.TryGetValue( state, out var frame ) ? sprites.GetValueOrDefault( frame.Sprite ) : null;
	private enum FrameAction { None, Look, PlaySound }
	private readonly Dictionary<int, (int Sprite, int Frame, int Duration, int Next, int Arg1, int Arg2)> frames = [];
	private readonly Dictionary<int, FrameAction> actions = [];
	private readonly Dictionary<int, string> sounds = [];
	private readonly Dictionary<int, string> sprites = [];
	internal AmmoPool[] Ammo { get; } = AmmoPools.Defaults.ToArray();

	internal Dehacked( WadStack stack )
	{
		foreach ( var wad in stack.Wads.Reverse() )
			if ( wad.FindLump( "DEHACKED" ) is { } lump ) Read( Encoding.Latin1.GetString( lump.ReadAllBytes() ) );
		for ( int i = 0; i < Ammo.Length; i++ )
			if ( Ammo[i] != AmmoPools.Defaults[i] ) Ammo[i] = Ammo[i] with { Directory = $"{stack.Primary.Name}/ammo" };
	}

	internal int ActorId( int slot ) => actors.GetValueOrDefault( slot );

	private string ItemSprite( int sprite )
	{
		int index = sprite - 78;
		return sprites.GetValueOrDefault( sprite ) ?? ((uint)index < ItemSprites.Length ? ItemSprites[index] : null);
	}

	internal ThingType Pickup( ThingType type )
	{
		if ( type.Category is not (ThingCategory.Weapon or ThingCategory.Ammo) ) return type;
		int index = Array.IndexOf( PickupIds, type.Id );
		if ( index < 0 || properties.GetValueOrDefault( 64 + index )?.InitialFrame is not int state || !frames.TryGetValue( state, out var frame ) || frame.Duration >= 0 ) return type;
		string sprite = ItemSprite( frame.Sprite );
		int letter = frame.Frame & 0x7fff;
		if ( sprite is null || letter > 28 ) return type;
		return type with { Sprite = sprite, Frames = ((char)('A' + letter)).ToString(), Flags = type.Flags | ((frame.Frame & 0x8000) != 0 ? ThingTypeFlags.Bright : 0) };
	}

	private readonly Dictionary<string, int> misc = new( StringComparer.OrdinalIgnoreCase );
	internal int Misc( string key, int fallback ) => misc.GetValueOrDefault( key, fallback );
	internal int InitialBullets => Misc( "Initial Bullets", 50 );
	internal readonly Dictionary<string, string> FinaleTexts = new( StringComparer.OrdinalIgnoreCase );

	private enum Section { None, Misc, Ammo, Thing, Frame, Weapon, Sprites, Sounds, CodePointers, Strings }

	private void Read( string patch )
	{
		var section = Section.None;
		int slot = -1;
		Actor actor = null;
		var lines = patch.AsSpan().EnumerateLines();
		while ( lines.MoveNext() )
		{
			var text = lines.Current.Trim();
			if ( text.IsEmpty || text[0] == '#' ) continue;
			int eq = text.IndexOf( '=' );
			if ( eq < 0 )
			{
				section = Section.None;
				if ( text.Equals( "[STRINGS]", StringComparison.OrdinalIgnoreCase ) ) { section = Section.Strings; continue; }
				if ( text.Equals( "[SPRITES]", StringComparison.OrdinalIgnoreCase ) ) { section = Section.Sprites; continue; }
				if ( text.Equals( "[SOUNDS]", StringComparison.OrdinalIgnoreCase ) ) { section = Section.Sounds; continue; }
				if ( text.Equals( "[CODEPTR]", StringComparison.OrdinalIgnoreCase ) ) { section = Section.CodePointers; continue; }
				int split = text.IndexOfAny( ' ', '\t' );
				if ( split < 0 ) continue;
				var number = text[(split + 1)..].TrimStart();
				int end = number.IndexOfAny( ' ', '\t', '(' );
				if ( !int.TryParse( end < 0 ? number : number[..end], out slot ) || slot < 0 ) continue;
				var name = text[..split];
				if ( name.Equals( "Thing", StringComparison.OrdinalIgnoreCase ) )
				{
					section = Section.Thing;
					if ( !properties.TryGetValue( slot, out actor ) ) properties[slot] = actor = new();
					int title = number.IndexOf( '(' );
					if ( title >= 0 && number[^1] == ')' ) actor.Title = number[(title + 1)..^1].Trim().ToString();
				}
				else if ( name.Equals( "Misc", StringComparison.OrdinalIgnoreCase ) ) section = Section.Misc;
				else if ( name.Equals( "Weapon", StringComparison.OrdinalIgnoreCase ) ) section = Section.Weapon;
				else if ( name.Equals( "Frame", StringComparison.OrdinalIgnoreCase ) ) section = Section.Frame;
				else if ( name.Equals( "Ammo", StringComparison.OrdinalIgnoreCase ) && slot < Ammo.Length )
				{
					section = Section.Ammo;
					int title = number.IndexOf( '(' );
					if ( title >= 0 && number[^1] == ')' && !number[(title + 1)..^1].Trim().IsEmpty )
						Ammo[slot] = Ammo[slot] with { Title = number[(title + 1)..^1].Trim().ToString() };
				}
				continue;
			}

			var key = text[..eq].TrimEnd();
			var rhs = text[(eq + 1)..].TrimStart();
			if ( section == Section.Strings )
			{
				bool finale = key.Length == 6 && key.EndsWith( "TEXT", StringComparison.OrdinalIgnoreCase );
				var valueText = finale ? new StringBuilder() : null;
				while ( rhs.EndsWith( "\\" ) )
				{
					valueText?.Append( rhs[..^1] );
					if ( !lines.MoveNext() ) { rhs = default; break; }
					rhs = lines.Current.Trim();
				}
				if ( finale ) FinaleTexts[key.ToString()] = valueText.Append( rhs ).ToString().Replace( "\\n", "\n" );
				continue;
			}
			if ( section == Section.Sprites && rhs.Length == 4 && int.TryParse( key, out int sprite ) ) sprites[sprite] = rhs.ToString();
			if ( section == Section.Sounds && rhs.Length is > 0 and <= 6 && int.TryParse( key, out int sound ) ) sounds[sound] = "DS" + rhs.ToString();
			if ( section == Section.CodePointers && key.StartsWith( "FRAME ", StringComparison.OrdinalIgnoreCase ) && int.TryParse( key[6..], out int state ) )
			{
				if ( rhs.Equals( "Look", StringComparison.OrdinalIgnoreCase ) ) actions[state] = FrameAction.Look;
				else if ( rhs.Equals( "PlaySound", StringComparison.OrdinalIgnoreCase ) ) actions[state] = FrameAction.PlaySound;
				else actions.Remove( state );
			}
			if ( !int.TryParse( rhs, out int value ) ) continue;
			switch ( section )
			{
				case Section.Misc when value >= 0:
					misc[key.ToString()] = value;
					break;
				case Section.Ammo when value >= 0:
					if ( key.Equals( "Max ammo", StringComparison.OrdinalIgnoreCase ) ) Ammo[slot] = Ammo[slot] with { Capacity = value };
					if ( key.Equals( "Per ammo", StringComparison.OrdinalIgnoreCase ) ) Ammo[slot] = Ammo[slot] with { Clip = value };
					break;
				case Section.Weapon:
					if ( key.Equals( "Bobbing frame", StringComparison.OrdinalIgnoreCase ) ) readyStates[slot] = value;
					break;
				case Section.Thing:
					if ( key.Equals( "First moving frame", StringComparison.OrdinalIgnoreCase ) ) actor.Moving = value;
					if ( key.Equals( "Width", StringComparison.OrdinalIgnoreCase ) ) actor.Radius = value >> 16;
					if ( key.Equals( "Height", StringComparison.OrdinalIgnoreCase ) ) actor.Height = value >> 16;
					if ( key.Equals( "Bits", StringComparison.OrdinalIgnoreCase ) ) actor.Flags = value;
					if ( key.Equals( "ID #", StringComparison.OrdinalIgnoreCase ) ) actors[slot - 1] = value;
					if ( key.Equals( "Initial frame", StringComparison.OrdinalIgnoreCase ) ) actor.InitialFrame = value;
					break;
				case Section.Frame:
					var frame = frames.GetValueOrDefault( slot, (Sprite: -1, Frame: 0, Duration: -1, Next: -1, Arg1: 0, Arg2: 0) );
					if ( key.Equals( "Sprite number", StringComparison.OrdinalIgnoreCase ) ) frame.Sprite = value;
					else if ( key.Equals( "Sprite subnumber", StringComparison.OrdinalIgnoreCase ) ) frame.Frame = value;
					else if ( key.Equals( "Unknown 1", StringComparison.OrdinalIgnoreCase ) ) frame.Arg1 = value;
					else if ( key.Equals( "Unknown 2", StringComparison.OrdinalIgnoreCase ) ) frame.Arg2 = value;
					else if ( key.Equals( "Next frame", StringComparison.OrdinalIgnoreCase ) ) frame.Next = value;
					else if ( key.Equals( "Duration", StringComparison.OrdinalIgnoreCase ) ) frame.Duration = value;
					else continue;
					frames[slot] = frame;
					break;
			}
		}
	}
}
