using GoldSrc.Maps;
using System;

namespace GoldSrc.CryOfFear;

public sealed class BossHealthDisplay : GameObjectSystem<BossHealthDisplay>
{
	sealed record Watch( PlayerController Viewer, BossHealthBar Bar, Monster Actor, int Maximum, int Health );

	readonly List<Watch> _watches = [];
	BossHealthBar _current;
	PlayerController _viewer;
	Texture _empty, _full;
	int _health, _maximum;

	public BossHealthDisplay( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishFixedUpdate, 0, UpdateHealth, "Cry of Fear boss health" );
		Listen( Stage.FinishUpdate, 0, Draw, "Cry of Fear boss health bar" );
	}

	internal void Track( BossHealthBar bar, Monster actor, PlayerController viewer )
	{
		var health = ReadHealth( actor, out var maximum );
		if ( health <= 0 || maximum <= 0 ) return;
		_watches.RemoveAll( watch => watch.Viewer == viewer );
		_watches.Add( new( viewer, bar, actor, maximum, health ) );
		bar.Publish( viewer, health, maximum );
	}

	static int ReadHealth( Monster actor, out int maximum )
	{
		maximum = 0;
		if ( !actor.IsValid() ) return 0;
		if ( actor.GetComponent<BookSimonHealth>() is { } pool )
		{
			maximum = (int)pool.MaximumHealth;
			return (int)pool.Health;
		}
		if ( actor.Npc is not { } npc || !npc.IsValid() ) return 0;
		maximum = (int)MathF.Max( npc.MaxHealth, npc.Health );
		return (int)npc.Health;
	}

	void UpdateHealth()
	{
		if ( !Networking.IsHost ) return;
		for ( var i = _watches.Count - 1; i >= 0; i-- )
		{
			var watch = _watches[i];
			if ( !watch.Viewer.IsValid() || !watch.Bar.IsValid() )
			{
				_watches.RemoveAt( i );
				continue;
			}
			var health = ReadHealth( watch.Actor, out _ );
			if ( health == watch.Health ) continue;

			watch.Bar.Publish( watch.Viewer, health, watch.Maximum );
			if ( health <= 0 ) _watches.RemoveAt( i );
			else _watches[i] = watch with { Health = health };
		}
	}

	internal void Show( BossHealthBar bar, PlayerController viewer, int health, int maximum )
	{
		if ( _current != bar )
		{
			_current = bar;
			_empty = Texture.Load( bar.EmptyTexture );
			_full = Texture.Load( bar.FullTexture );
		}
		_viewer = viewer;
		_health = health;
		_maximum = maximum;
	}

	internal static Rect BarBounds( Vector2 screen, Vector2 size ) =>
		new( new Vector2( MathF.Floor( screen.x / 2 ) - MathF.Floor( size.x / 2 ), size.y ), size );

	internal static Rect FillBounds( Rect bounds, int health, int maximum ) =>
		new( bounds.Position, new Vector2( MathF.Floor( bounds.Width * Math.Clamp( (float)health / maximum, 0, 1 ) ), bounds.Height ) );

	void Draw()
	{
		if ( !_current.IsValid() || !_viewer.IsValid() || _health <= 0 || _maximum <= 0 ||
			!_empty.IsValid() || !_full.IsValid() || Scene.Camera is not { } camera || !camera.IsValid() ) return;

		var bounds = BarBounds( camera.ScreenRect.Size, new Vector2( _full.Width, _full.Height ) );
		using var painter = camera.BeginHud();
		painter.Texture( _empty, bounds );
		painter.Clip( FillBounds( bounds, _health, _maximum ) );
		painter.Texture( _full, bounds );
	}
}
