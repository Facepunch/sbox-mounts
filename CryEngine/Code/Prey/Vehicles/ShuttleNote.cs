using System;
using Sandbox;
using Sandbox.UI;

namespace Prey.Vehicles;

/// <summary>What the pilot sees on their screen: how it's flown for a while, and how fast and how high it is all along. Only theirs.</summary>
internal sealed class ShuttleNote : Panel
{
	/// <summary>How long the keys are shown, in seconds.</summary>
	const float Lasts = 18;

	GameObject screen;
	Shuttle shuttle;
	Label state;
	Panel keys;
	RealTimeSince opened;

	/// <summary>The key that somebody has for one of the game's buttons.</summary>
	internal static string Key( string button ) => Input.GetButtonOrigin( button ) is { Length: > 0 } key ? key.ToUpperInvariant() : button.ToUpperInvariant();

	internal static ShuttleNote Open( Scene scene, Shuttle shuttle )
	{
		if ( Application.IsHeadless )
			return null;
		var go = scene.CreateObject( true );
		go.Name = "Shuttle controls";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var on = go.AddComponent<ScreenPanel>();
		on.ZIndex = 60;
		var note = new ShuttleNote { screen = go, shuttle = shuttle };
		note.Parent = on.GetPanel();
		note.Build();
		return note;
	}

	internal void Close()
	{
		if ( screen.IsValid() )
			screen.Destroy();
	}

	void Build()
	{
		opened = 0;
		AddClass( "shuttle" );
		StyleSheet.Parse( Looks );
		keys = new Panel { Parent = this };
		keys.AddClass( "keys" );
		foreach ( var (key, does) in new[]
		{
			("MOUSE", "Aim the nose"), ($"{Key( "Forward" )} / {Key( "Backward" )}", "Ahead and back"), ($"{Key( "Jump" )} / {Key( "Duck" )}", "Up and down"), ($"{Key( "Left" )} / {Key( "Right" )}", "Lean into a turn, or roll without gravity"),
			(Key( "Run" ), "Boost"), (Key( "Walk" ), "Look around"), (Key( "View" ), "See it from behind"), (Key( "Use" ), "Get up"),
		} )
		{
			var row = new Panel { Parent = keys };
			row.AddClass( "row" );
			new Label( key ) { Parent = row }.AddClass( "key" );
			new Label( does ) { Parent = row }.AddClass( "does" );
		}
		state = new Label( "" ) { Parent = this };
		state.AddClass( "state" );
	}

	public override void Tick()
	{
		if ( !shuttle.IsValid() )
		{
			Close();
			return;
		}
		keys.SetClass( "gone", opened > Lasts );
		var doing = shuttle.Landed ? "LANDED" : shuttle.Weightless ? "NO GRAVITY" : $"HEIGHT {(shuttle.Height > 399 ? "400+" : $"{shuttle.Height:0}")} M";
		state.Text = $"{shuttle.Speed:0} M/S     {doing}";
	}

	const string Looks = """
.shuttle { position: absolute; left: 0; right: 0; bottom: 46px; flex-direction: column; align-items: center; pointer-events: none; font-family: Inter; color: #d5e6ec; }
.shuttle .keys { flex-direction: row; flex-wrap: wrap; justify-content: center; max-width: 1180px; padding: 12px 20px; background-color: rgba( 3, 14, 24, 0.72 ); border-bottom: 1px solid rgba( 116, 157, 175, 0.45 ); opacity: 1; transition: opacity 0.8s ease-out; }
.shuttle .keys.gone { opacity: 0; }
.shuttle .row { flex-direction: row; align-items: center; margin: 4px 14px; }
.shuttle .key { font-size: 16px; font-weight: 700; color: #ffcc33; margin-right: 8px; }
.shuttle .does { font-size: 16px; }
.shuttle .state { margin-top: 10px; font-size: 20px; letter-spacing: 2px; text-shadow: 0 0 4px rgba( 0, 0, 0, 0.9 ); }
""";
}
