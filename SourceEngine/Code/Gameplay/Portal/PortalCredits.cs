using System;
using System.Globalization;
using System.IO;
using Sandbox.UI;

namespace Source1.Portals;

/// <summary>Displays the installed game's staff list on a local screen.</summary>
[Hide]
public sealed class PortalCredits : Component, IMapInput, IMapOutputs
{
	[Property] public string[] Lines { get; set; } = [];
	[Property] public float Delay { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public Doo OnCreditsDone { get; set; }

	[Sync( SyncFlags.FromHost )] public TimeSince? Started { get; private set; }
	GameObject _screen;
	Label _text;
	string _staff;
	int _printed;

	internal void ReadStaff( SourceGameMount mount )
	{
		const string path = "scripts/credits.txt";
		if ( !mount.TryOpenContentFile( path, out var stream ) ) return;
		using var reader = new StreamReader( stream );
		var root = ScriptManifest.Parse( reader.ReadToEnd(), path, _ => { } ).FirstOrDefault();
		var names = root?.GetBlock( "OutroCreditsNames" );
		if ( names is null ) return;
		Lines = names.Children.Where( x => !x.IsBlock ).Select( x => x.Name ).ToArray();
		var settings = root.GetBlock( "CreditsParams" );
		Delay = Seconds( "scrollcreditsstart", 6 );
		Duration = Seconds( "scrolltime", 57 );

		float Seconds( string key, float fallback ) =>
			settings is not null && settings.Values.TryGetValue( key, out var text )
				&& float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var time ) && float.IsFinite( time ) && time >= 0
					? time : fallback;
	}

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnCreditsDone = output( "OnCreditsDone", false );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "RollPortalOutroCredits", StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( Roll ) ) : null;

	public void Roll()
	{
		if ( Networking.IsHost ) Started = 0;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Started is not { } age || age < Delay + Duration ) return;
		Started = null;
		// Mounted games keep running after the outro. Return the view and
		// controls without executing the map's client disconnect commands.
		foreach ( var camera in Scene.GetAllComponents<MapViewControl>() )
			if ( camera.Ride && camera.Viewing ) camera.EndView();
		foreach ( var fade in Scene.GetAllComponents<MapFade>() )
			if ( fade.StayOut ) fade.Stop();
		if ( OnCreditsDone is not null ) RunDoo( OnCreditsDone );
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless ) return;
		if ( Started is not { } age || age < Delay || Duration <= 0 )
		{
			Clear();
			return;
		}

		if ( !_screen.IsValid() )
		{
			_staff = string.Join( "\n", Lines );
			_screen = new GameObject( true, "Staff roll" );
			_screen.NetworkMode = NetworkMode.Never;
			_screen.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var screen = _screen.AddComponent<ScreenPanel>();
			screen.ZIndex = 10001;
			var panel = screen.AddOverlay();
			panel.Style.BackgroundColor = Color.Black;
			panel.Style.AlignItems = Align.Center;
			panel.Style.JustifyContent = Justify.Center;
			_text = panel.AddChild<Label>();
			_text.Style.FontFamily = "Consolas";
			_text.Style.FontSize = Length.ViewHeight( 2.5f );
			_text.Style.FontColor = new Color( 1, 0.74f, 0.36f );
			_text.Style.WhiteSpace = WhiteSpace.Pre;
			_text.Style.Width = Length.Percent( 64 );
			_text.Style.Height = Length.Percent( 80 );
			_printed = -1;
		}

		int count = (int)(_staff.Length * Math.Clamp( ((float)age - Delay) / Duration, 0, 1 ));
		if ( count == _printed ) return;
		_printed = count;
		int first = count;
		for ( int rows = 0; first > 0 && rows < 22; )
			if ( _staff[--first] == '\n' ) rows++;
		_text.Text = _staff[first..count] + "_";
	}

	void Clear()
	{
		if ( _screen.IsValid() ) _screen.Destroy();
		_screen = null;
		_text = null;
		_staff = null;
	}

	protected override void OnDisabled() => Clear();
}
