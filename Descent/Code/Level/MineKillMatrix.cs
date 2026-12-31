using System;

namespace Descent;

public partial class GameMount
{
	internal Texture StarPage()
	{
		var raw = ReadHogEntry( "stars.pcx" );
		return Texture.Create( 320, 200 ).WithName( "Descent results" )
			.WithData( MineScorePage.Background( raw, Palette ) ).Finish();
	}
}

public sealed partial class PyroGX
{
	[Sync( SyncFlags.FromHost )] internal string Callsign { get; set; }
}

public sealed partial class DescentLevel
{
	Texture _stars;
	PyroGX[] _rows;

	// KMATRIX.C sorts by net kills, shows suicides on the diagonal and
	// uses the original 320x200 stars page. Never retain actors between draws.
	internal void DrawKillMatrix( CameraComponent camera )
	{
		var mount = GameMount.Current;
		if ( mount?.MineMessages is not { } text ) return;
		_stars ??= mount.StarPage();
		_rows ??= new PyroGX[8];
		int count = 0;
		foreach ( var player in Scene.GetAllComponents<PyroGX>() )
		{
			if ( player.SimulationOwner != this || count >= 8 ) continue;
			int j = count++;
			while ( j > 0 && _rows[j - 1].Kills < player.Kills ) { _rows[j] = _rows[j - 1]; j--; }
			_rows[j] = player;
		}
		try
		{
			using var p = camera.BeginHud();
			p.Texture( _stars, p.Bounds, Color.White, Sandbox.Rendering.FilterMode.Point );
			p.Scale( p.Bounds.Width / 320, p.Bounds.Height / 200 );
			var hud = mount.GetCockpit();
			int x = (300 - (70 + count * 25)) / 2;
			hud.Label( p, text[9], 160, 15, Color.White, true, 0 );
			hud.Label( p, text[10], x + 70 + count * 25, 40, Color.White, false, 0 );
			hud.Label( p, text[11], x, 55 + count * 9, Color.White, false, 0 );
			Span<char> digits = stackalloc char[12];
			for ( int i = 0; i < count; i++ )
			{
				var row = _rows[i];
				int y = 50 + i * 9;
				var name = row.Callsign.AsSpan();
				if ( !name.IsEmpty )
				{
					hud.Label( p, name[..Math.Min( 8, name.Length )], x, y, Color.White, false, 0 );
					hud.Label( p, name[..1], x + 70 + i * 25, 40, Color.White, false, 0 );
				}
				for ( int j = 0; j < count; j++ )
				{
					int value = 0;
					if ( _network.IsValid() ) _network.KillMatrix.TryGetValue( 8 * row.PlayerSlot + _rows[j].PlayerSlot, out value );
					if ( i == j ) value = -value;
					if ( value.TryFormat( digits, out int length ) )
						hud.Label( p, digits[..length], x + 70 + j * 25, y, Color.White * (value == 0 ? 10f / 31 : 25f / 31), false, 0 );
				}
				if ( row.Kills.TryFormat( digits, out int n ) ) hud.Label( p, digits[..n], x + 70 + count * 25, y, Color.White, false, 0 );
				if ( row.Deaths.TryFormat( digits, out n ) ) hud.Label( p, digits[..n], x + 70 + i * 25, 55 + count * 9, Color.White, false, 0 );
			}
		}
		finally { Array.Clear( _rows ); }
	}
}
