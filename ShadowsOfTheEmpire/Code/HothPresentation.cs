using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// rbgn 3 is networked once for the entire map, including the briefing re-wakes.
// Only publish transitions. The peer's local scene supplies messages and glyphs.
public sealed partial class HothGenerator
{
	internal enum Shot { Pending, Briefing, Flight, Clear, Generator, Fade, Results }
	[Sync( SyncFlags.FromHost )] int ShotId { get; set; }
	internal Shot Phase => (Shot)ShotId;
	[Sync( SyncFlags.FromHost )] internal int Wave { get; private set; }
	[Sync( SyncFlags.FromHost )] float Started { get; set; }
	[Sync( SyncFlags.FromHost )] float Direction { get; set; }
	[Sync( SyncFlags.FromHost )] Guid Focus { get; set; }
	[Sync( SyncFlags.FromHost )] Vector3 FixedEye { get; set; }
	[Sync( SyncFlags.FromHost )] int Seconds { get; set; }
	[Sync( SyncFlags.FromHost )] int Points { get; set; }
	[Sync( SyncFlags.FromHost )] int Reserves { get; set; }
	HothMission owner;
	internal bool Cinematic => Phase is not (Shot.Pending or Shot.Flight);
	string[] rows;

	void SetShot( Shot shot )
	{
		Started = Time.Now;
		ShotId = (int)shot;
	}

	internal void Introduce( int wave, Component focus )
	{
		Wave = wave;
		Focus = focus.Id;
		Direction = Game.Random.Float() > .5f ? 1 : -1;
		SetShot( Shot.Briefing );
	}

	internal void Fly() => SetShot( Shot.Flight );

	internal void StageClear( int wave )
	{
		Wave = wave;
		// 47265A–4726D6 places the lead at 75 and adds a fixed camera offset.
		var pilot = owner.Lead;
		if ( pilot.IsValid() )
		{
			Focus = pilot.Id;
			var position = owner.WorldTransform.PointToLocal( pilot.WorldPosition );
			pilot.WorldPosition = owner.WorldTransform.PointToWorld( position.WithZ( 75 * PcMeshes.Scale ) );
			FixedEye = pilot.WorldPosition + owner.WorldRotation *
				(new Vector3( Game.Random.Float(-30,30), Game.Random.Float(-30,30), 150 ) * PcMeshes.Scale);
		}
		SetShot( Shot.Clear );
	}

	[Sync( SyncFlags.FromHost )] float CutAt { get; set; }
	internal void Cut()
	{
		CutAt = Time.Now;
		SetShot( Shot.Generator );
	}
	internal void FadeOut() => SetShot( Shot.Fade );
	internal void ShowResults( HothBattle battle )
	{
		Seconds = (int)battle.Elapsed;
		Points = battle.Points;
		Reserves = battle.Reserves;
		SetShot( Shot.Results );
	}

	protected override void OnUpdate()
	{
		if ( recovering ) Recover();
		if ( Phase == Shot.Results && Input.Pressed( "Use" ) ) Continue();
	}

	internal void Continue()
	{
		if ( Phase != Shot.Results || Scene != Game.ActiveScene ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !player.Active ) continue;
			if ( Networking.IsHost ) Accept( player );
			else Request( Id, player.Id );
			return;
		}
	}

	[Rpc.Host( NetFlags.Reliable )]
	static void Request( Guid id, Guid playerId )
	{
		var scene = Game.ActiveScene;
		if ( scene?.Directory.FindComponentByGuid( id ) is not HothGenerator source ||
			!source.IsValid() || !source.Active || Rpc.Caller is not { IsActive: true } ||
			scene.Directory.FindComponentByGuid( playerId ) is not PlayerController player ||
			!player.IsValid() || !player.IsProxy || player.Network.Owner != Rpc.Caller ) return;
		source.Accept( player );
	}

	void Accept( PlayerController player )
	{
		if ( Networking.IsHost && player.Active && Phase == Shot.Results && owner.IsValid() &&
			owner.Active && owner.ResultsReady ) CampaignTransfer.FinishHoth( owner );
	}

	// 474340 and 4718C0. PC rows use -cos, -sin in world XY. The target
	// offset is applied after constructing the orbit around the actor origin.
	internal static (Vector3 Eye, Vector3 Aim, int Y) Orbit( int wave, float seconds, float direction )
	{
		var (radius,height,offset,rate,y) = wave switch
		{
			0 => (30,-15,-10,35,112),
			1 => (75,11,20,40,112),
			2 => (100,10,40,30,96),
			3 => (100,110,20,30,88),
			_ => (400,100,0,-20,112)
		};
		float angle = ((wave == 4 ? 90 : 30) + seconds * rate * direction) * MathF.PI / 180;
		return (new Vector3( -MathF.Cos(angle)*radius, -MathF.Sin(angle)*radius, height ) * PcMeshes.Scale,
			Vector3.Up * (offset * PcMeshes.Scale), y);
	}

	protected override void OnPreRender()
	{
		if ( !Cinematic || Scene.IsEditor || !Scene.Camera.IsValid() ||
			Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount mount ) return;
		var camera = Scene.Camera;
		float age = Math.Max( 0, Time.Now - Started );
		var hud = mount.Instruments();
		using var painter = camera.BeginHud();
		if ( Phase == Shot.Fade )
		{
			var offset = Orbit( 4, Math.Max( 0, Time.Now - CutAt ), 1 ).Eye;
			camera.WorldPosition = WorldPosition + WorldRotation * offset;
			camera.WorldRotation = Rotation.LookAt( WorldPosition - camera.WorldPosition );
		}
		if ( Phase is Shot.Fade or Shot.Results )
		{
			painter.Texture( Texture.White, painter.Bounds, Color.Black.WithAlpha( Phase == Shot.Results ? 1 : Math.Min( 1, age/2 ) ) );
			if ( Phase == Shot.Results )
			{
				rows ??= VehicleHud.Score( Connection.Local?.DisplayName ?? "", Seconds, Points, Reserves );
				hud.Results( painter, rows, age, Points > 1 );
			}
			return;
		}
		var level = owner?.Level ?? mount.GetByPath( HothLevel.Campaign ) as HothLevel;
		if ( level?.Messages == null ) return;
		bool intro = Phase == Shot.Briefing;
		bool generator = Phase == Shot.Generator;
		var actor = generator ? this : Scene.Directory.FindComponentByGuid( Focus );
		var (eye,aim,y) = Orbit( generator ? 4 : Wave, age, generator ? 1 : Direction );
		if ( actor.IsValid() )
		{
			var center = actor.WorldPosition;
			var relative = generator || intro;
			var orientation = generator ? WorldRotation : owner?.WorldRotation ?? Rotation.Identity;
			camera.WorldPosition = relative ? center + orientation * eye : FixedEye;
			camera.WorldRotation = Rotation.LookAt( center + (relative ? orientation * aim : Vector3.Zero) - camera.WorldPosition );
		}
		int id = intro ? 9 + Wave : Wave == 3 ? 16 : 8;
		float alpha = intro ? 10-age : generator ? 1 : age+.1f;
		hud.Message( painter, level.Messages[id], intro ? y : Wave == 3 ? 112 : 50, alpha );
	}
}

internal sealed partial class VehicleHud
{
	void Center( Painter painter, string text, int y, Color color, bool outlined )
	{
		var glyphs = outlined ? outline : font;
		int width = 0;
		int Index( char c )
		{
			int index = Letters.IndexOf( c );
			return index < 0 ? Letters.IndexOf( '?' ) : index;
		}
		foreach ( char c in text ) width += glyphs[Index( c )].Advance;
		float scale = painter.Bounds.Height / 240f;
		float x = painter.Bounds.Width * .5f - (width/2) * scale;
		foreach ( char c in text )
		{
			var g = glyphs[Index( c )];
			if ( g.Image != null )
				painter.Texture( g.Image, new Rect( x+g.X*scale, (y+g.Y)*scale,
					g.Image.Width*scale, g.Image.Height*scale ), color );
			x += g.Advance * scale;
		}
	}

	internal void Message( Painter painter, string[] lines, int y, float alpha )
	{
		foreach ( var line in lines )
		{
			Center( painter, line, y, Color.Yellow.WithAlpha( Math.Clamp( alpha, 0, 1 ) ), true );
			y += 10;
		}
	}

	internal static string[] Score( string name, int seconds, int points, int reserves )
	{
		int bonus = HothBattle.Bonus( points );
		return [
			"Player: " + name,
			$"Time  {seconds/3600}:{seconds/60%60:00}:{seconds%60:00}",
			$"Challenge Points: {points} of 3",
			$"Challenge Point Bonus: {bonus} " + (bonus == 1 ? "Life" : "Lives"),
			$"Total Lives: {HothBattle.Total( reserves, points )}",
			reserves + bonus < 2 ? "Increasing lives to minimum" : ""
		];
	}

	// 426920. The use action is accepted throughout the reveal.
	internal void Results( Painter painter, string[] rows, float age, bool bonus )
	{
		var red = Tint(128,32,32,(int)Math.Clamp(age*127.5f,0,255));
		Center( painter, "_______________________________________", 20, red, false );
		Center( painter, "_______________________________________", 60, red, false );
		Center( painter, "__________________________________", 40, red, false );
		Center( painter, "Level Complete", 30, Tint(255,16,64,(int)Math.Clamp(age*127.5f,0,255)), false );
		Center( painter, "_____________________________________", 135, red, false );
		ReadOnlySpan<int> ys = [50,75,90,105,120];
		for ( int i=0; i<ys.Length; i++ )
		{
			float alpha = Math.Clamp( (age-i-1)*2, 0, 1 );
			if ( alpha <= 0 ) break;
			var color = i switch
			{
				0 => Tint(255,64,64,255),
				1 => Tint(100,100,255,255),
				2 => Tint(165,165,190,255),
				3 => Tint(0,bonus ? Game.Random.Int(128,250) : 180,0,255),
				_ => Tint(0,200,0,255)
			};
			int y = ys[i];
			if ( i == 4 && rows[5].Length > 0 )
			{
				Center( painter, rows[5], y-4, color.WithAlpha( alpha ), false );
				y += 8;
			}
			Center( painter, rows[i], y, color.WithAlpha( alpha ), false );
		}
		Center( painter, "Press E to continue", 200, Color.Yellow, false );
	}
}
