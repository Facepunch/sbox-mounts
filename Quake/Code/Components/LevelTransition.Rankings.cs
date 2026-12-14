using Sandbox.Rendering;

namespace Quake;

partial class LevelTransition
{
	private readonly Dictionary<System.Guid, int> frags = [];
	[Sync( SyncFlags.FromHost )] private NetList<string> Rankings { get; set; } = new();

	internal void ScoreDeath( GameObject victim, GameObject instigator )
	{
		if ( Intermission ) return;
		var killer = instigator.IsValid() ? instigator.GetComponentInParent<PlayerController>() : null;
		var credited = killer.IsValid() ? killer.GameObject : victim;
		if ( credited.Network.Owner is not { } owner ) return;
		Award( owner, credited == victim ? -1 : 1 );
	}

	internal void Award( Connection owner, int points ) => frags[owner.Id] = frags.GetValueOrDefault( owner.Id ) + points;

	private void CollectRankings()
	{
		Rankings.Clear();
		foreach ( var player in Connection.All.OrderByDescending( player => frags.GetValueOrDefault( player.Id ) ) )
			Rankings.Add( $"{frags.GetValueOrDefault( player.Id ),3}  {player.DisplayName}" );
	}

	private void DrawRankings( Painter painter, Rect bounds, float scale )
	{
		float y = bounds.Top + 48 * scale;
		foreach ( var row in Rankings )
		{
			if ( y + 8 * scale > bounds.Bottom - 34 * scale ) break;
			Glyphs.Draw( painter, Charset, row, new Rect( bounds.Center.x - 96 * scale, y, 192 * scale, 8 * scale ), scale );
			y += 10 * scale;
		}
	}
}
