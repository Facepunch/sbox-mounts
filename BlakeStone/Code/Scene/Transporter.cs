using System;
using Sandbox;
using Sandbox.UI;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	Transporter menu;

	// Source ClosePanel(false) replaces the local menu without a cancel RPC.
	void CloseTransporter()
	{
		if ( menu.IsValid() ) menu.GameObject.Destroy();
		menu = null;
	}

	internal void OpenTransporter( int unlocked, bool red, Action<int> select, Action cancel )
	{
		if ( Application.IsHeadless || MapSlot % 15 is < 1 or > 10 ) return;
		CloseTransporter();
		var go = Modal( "Transporter" );
		menu = go.AddComponent<Transporter>();
		var level = Areas?.Map ?? ((BlakeStoneMount)Sandbox.Mounting.Directory.Get( "bstone" )).Maps.Decode( MapSlot );
		menu.Initialize( level, MapSlot % 15, unlocked, red, select, cancel );
		go.Enabled = true;
	}

	GameObject Modal( string name )
	{
		var go = new GameObject( GameObject, false, name );
		go.NetworkMode = NetworkMode.Never;
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var screen = go.AddComponent<ScreenPanel>();
		screen.ZIndex = 100;
		screen.Scale = 1080f / Screen.Height;
		return go;
	}
}

public sealed class Transporter : PanelComponent
{
	int current, unlocked;
	bool red;
	Action<int> select;
	Action cancel;
	Texture radar;
	Label message;

	internal void Initialize( Level level, int floor, int mask, bool hasRed, Action<int> choose, Action close )
	{
		current = floor;
		unlocked = mask;
		red = hasRed;
		select = choose;
		cancel = close;
		radar = Texture.Create( 256, 256 ).WithData( Elevator.Radar( level ) ).Finish();
	}

	internal void Reply( string text )
	{
		if ( message != null ) message.Text = text;
	}

	void Close()
	{
		var send = cancel;
		cancel = null;
		GameObject.Destroy();
		send?.Invoke();
	}

	protected override void OnUpdate()
	{
		if ( Input.EscapePressed ) Close();
	}

	protected override void OnDestroy()
	{
		select = null;
		cancel = null;
		message = null;
		radar?.Dispose();
		radar = null;
		base.OnDestroy();
	}

	protected override void OnTreeFirstBuilt()
	{
		if ( radar == null ) return;
		Panel.Style.Set( "position:absolute; left:0; right:0; top:0; bottom:0; align-items:center; justify-content:center; pointer-events:all;" );
		var card = Panel.AddChild<Panel>();
		card.Style.Set( "position:relative; width:340px; height:474px; background-color:rgba(20,20,20,0.941); border-radius:4px; color:white; font-size:13px;" );
		var map = card.AddChild<Image>();
		map.Style.Set( "position:absolute; left:14px; top:106px; width:312px; height:312px;" );
		map.Texture = radar;
		Label Line( int y, int height, string text, string extra )
		{
			var line = card.AddChild<Label>();
			line.Style.Set( $"position:absolute; left:14px; top:{y}px; width:312px; height:{height}px;" + extra );
			line.Text = text;
			return line;
		}
		Line( 0, 36, "TRANSPORTER", "left:0; width:340px; padding:6px 20px; background-color:#1e1e46; font-size:22px;" );
		int next = Elevator.Next( unlocked );
		bool ready = red && next <= 10 && next != current;
		message = Line( 42, 54, ready ? $"FLOOR {next} AVAILABLE - NEXT LEVEL\nSelect it to use your red access card."
			: "Current floor: Select a floor.", "white-space:pre-wrap; font-weight:bold; color:" + (ready ? "#8cffa0;" : "#dcdc8c;") );
		const string button = "pointer-events:all; cursor:pointer; text-align:center; padding-top:5px; border-radius:2px;";
		for ( int i = 1; i <= 10; i++ )
		{
			int floor = i;
			bool here = floor == current, available = ready && floor == next;
			bool locked = (unlocked & (1 << (floor - 1))) == 0;
			string suffix = here ? "  (current)" : available ? "  -- NEXT LEVEL" : !locked ? "  (available)"
				: floor == next ? "  -- NEED RED KEY" : "  -- LOCKED";
			string color = here ? "60,60,110" : available ? "35,110,50" : locked ? "90,30,30" : "40,70,40";
			var row = Line( 102 + (floor - 1) * 30, 26, $"FLOOR {floor}{suffix}", button +
				$"background-color:rgba({color},0.804);" + (available ? "border:2px solid #8cffa0; padding-top:3px; font-weight:bold;" : "") );
			if ( available ) row.Tooltip = "Continue to the next level. Uses your red access card.";
			if ( here || select == null ) continue;
			row.AddEventListener( "onclick", () =>
			{
				var cue = GameResource.Load<SoundEvent>( "mount://bstone/sounds/106.sound" );
				if ( cue != null ) Sound.Play( cue, Scene.Camera.WorldPosition );
				select?.Invoke( floor );
			} );
		}
		Line( 406, 18, red ? "RED access card: held" : "RED access card: none", red ? "color:#dc5050;" : "color:#8c8c8c;" );
		Line( 432, 30, "Cancel", button + "left:110px; width:120px; background-color:#ddd; color:#202020;" )
			.AddEventListener( "onclick", Close );
	}
}
