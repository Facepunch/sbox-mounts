using System;
using System.Text;

namespace Doom.Wad;

partial class Dehacked
{
	private sealed class Actor
	{
		public string Title;
		public int? InitialFrame;
		public int Radius = 20, Height = 16, Flags, Moving;
	}

	private readonly Dictionary<int, Actor> properties = [];

	internal Dictionary<int, ThingType> Decorations()
	{
		var types = new Dictionary<int, ThingType>();
		foreach ( var (slot, id) in actors )
		{
			if ( id <= 0 || ThingTypes.All.ContainsKey( id ) ) continue;
			var actor = properties[slot + 1];
			if ( (actor.Flags & ~(2 | 256 | 512)) != 0 || actor.Radius <= 0 || actor.Height <= 0 ) continue;
			if ( actor.InitialFrame is not int start || !frames.TryGetValue( start, out var first ) ) continue;
			if ( first.Sprite < 0 && actions.GetValueOrDefault( start ) == FrameAction.Look && actions.GetValueOrDefault( actor.Moving ) == FrameAction.PlaySound
				&& frames.TryGetValue( actor.Moving, out var play ) && play.Duration > 0 && (play.Next is -1 or 0 || play.Next == actor.Moving)
				&& sounds.TryGetValue( play.Arg1, out var sound ) )
			{
				types[id] = new AmbientSound.Definition( id, Name( actor.Title ?? sound, id ), sound, play.Duration, play.Next != 0, play.Arg2 != 0 );
				continue;
			}
			string sprite = ItemSprite( first.Sprite );
			if ( sprite is null || IdleFrames( start ) is not { } letters ) continue;
			var flags = ThingTypeFlags.None;
			if ( (actor.Flags & 2) != 0 ) flags |= ThingTypeFlags.Solid;
			if ( (actor.Flags & 256) != 0 ) flags |= ThingTypeFlags.Hanging;
			if ( (first.Frame & 0x8000) != 0 ) flags |= ThingTypeFlags.Bright;
			types[id] = new( id, Name( actor.Title ?? sprite, id ), ThingCategory.Decoration, sprite, letters, Math.Max( 0, first.Duration ), actor.Radius, actor.Height, flags );
		}
		return types;
	}

	private static string Name( string title, int id )
	{
		var chars = title.ToLowerInvariant().Select( c => char.IsAsciiLetterOrDigit( c ) ? c : ' ' ).ToArray();
		return string.Join( '_', new string( chars ).Split( ' ', StringSplitOptions.RemoveEmptyEntries ) ) + $"_{id}";
	}

	private string IdleFrames( int start )
	{
		var first = frames[start];
		var letters = new StringBuilder();
		int state = start;
		var visited = new HashSet<int>();
		do
		{
			if ( !visited.Add( state ) || !frames.TryGetValue( state, out var f ) || f.Sprite != first.Sprite
				|| f.Duration != first.Duration || f.Duration == 0 || ((f.Frame ^ first.Frame) & 0x8000) != 0 || (uint)(f.Frame & 0x7fff) > 28 ) return null;
			letters.Append( (char)('A' + (f.Frame & 0x7fff)) );
			if ( f.Duration < 0 ) break;
			state = f.Next;
		} while ( state != start );
		return letters.ToString();
	}
}
