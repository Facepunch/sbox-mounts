using Sandbox;
using Sandbox.UI;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	internal FloorStats Stats = new();
	double nextExtraction;
	bool won;
	Rigidbody heldBody;

	void CheckExtraction()
	{
		if ( won || Time.Now < nextExtraction ) return;
		nextExtraction = Time.Now + .2;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( p.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			var pos = p.WorldPosition - WorldPosition;
			if ( Areas.Tile( Cell( pos.x ), Cell( pos.y ) ) != 157 ) continue;
			CompleteMission( p );
			return;
		}
	}

	internal void GeneratorVictory( GameObject attacker )
	{
		if ( won || Portable ) return;
		var player = attacker.IsValid() ? attacker.GetComponentInParent<PlayerController>( true ) : null;
		if ( player.IsValid() )
		{
			CompleteMission( player );
			return;
		}
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !BlakeActor.SourcePlayer( p ) ) continue;
			CompleteMission( p );
			return;
		}
	}

	void CompleteMission( PlayerController p )
	{
		var owner = p.Network.Owner ?? Connection.Local;
		if ( won || owner == null ) return;
		won = true;
		viewing.Remove( owner );
		using ( Rpc.FilterInclude( owner ) )
			Victory( p, Stats.Points, Stats.TotalPoints, Stats.Alive, Stats.TotalInf, Stats.Kills, Stats.TotalEnemy );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Victory( PlayerController p, int points, int total, int alive, int informants, int kills, int enemies )
	{
		if ( Application.IsHeadless || !p.IsValid() ) return;
		CloseTransporter();
		if ( p.Body.IsValid() && p.Body.MotionEnabled )
		{
			heldBody = p.Body;
			heldBody.MotionEnabled = false;
		}
		var go = Modal( "Mission result" );
		go.AddComponent<MissionResult>().Result = new FloorStats
		{
			Points = points,
			TotalPoints = total,
			Alive = alive,
			TotalInf = informants,
			Kills = kills,
			TotalEnemy = enemies
		};
		go.Enabled = true;
	}
}

public sealed class MissionResult : PanelComponent
{
	internal FloorStats Result;
	protected override void OnTreeFirstBuilt()
	{
		var s = Result;
		if ( s == null ) return;
		Panel.Style.Set( "position:absolute; left:0; right:0; top:0; bottom:0; align-items:center; justify-content:center; pointer-events:all;" );
		var card = Panel.AddChild<Panel>();
		card.Style.Set( "position:relative; width:360px; height:300px; background-color:rgba(20,20,20,0.94); border-radius:4px; color:#d2dcd2; font-size:13px;" );
		void Line( int y, string text, string extra = "" )
		{
			var label = card.AddChild<Label>();
			label.Style.Set( $"position:absolute; left:20px; top:{y}px; width:320px; height:18px;" + extra );
			label.Text = text;
		}
		void Row( int y, string name, int value, int total, bool narrow = true )
		{
			int pct = FloorStats.Ratio( total, value ) & 255;
			if ( narrow ) { value &= 255; total &= 255; }
			Line( y, total == 0 ? $"{name}: N/A" : $"{name}: {value} / {total}  ({pct}%)" );
		}
		Line( 0, "MISSION COMPLETE", "left:0; width:360px; height:36px; padding:6px 20px; background-color:#1e461e; color:white; font-size:22px;" );
		Line( 44, "You've reached the extraction point.", "color:#c8dcc8; font-weight:bold;" );
		Row( 76, "TOTAL POINTS", s.Points, s.TotalPoints, false );
		Row( 98, "INFORMANTS ALIVE", s.Alive, s.TotalInf );
		Row( 120, "ENEMY DESTROYED", s.Kills, s.TotalEnemy );
		Line( 150, $"OVERALL FLOOR: {s.Overall & 255}%", "color:#e6e6b4;" );
		// Lua computes overallFloor only at mission completion, never on ordinary elevator departure.
		Line( 172, $"OVERALL MISSION: {FloorStats.Ratio( 11 * 300, s.Raw ) & 255}%", "color:#e6e6b4;" );
		var close = card.AddChild<Label>();
		close.Style.Set( "position:absolute; left:120px; top:250px; width:120px; height:30px; background-color:#dddddd; color:#202020; text-align:center; padding-top:6px; cursor:pointer; pointer-events:all;" );
		close.Text = "Close";
		close.AddEventListener( "onclick", () => GameObject.Destroy() );
	}
}
