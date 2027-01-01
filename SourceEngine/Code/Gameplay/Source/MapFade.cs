using System;
using Sandbox.UI;

namespace Source1;

/// <summary>Source env_fade. A new map fade replaces the previous one on the affected screen.</summary>
[Hide]
public sealed class MapFade : Component, IMapInput, IMapOutputs
{
	[Property] public Color Tint { get; set; }
	[Property] public bool FadeIn { get; set; }
	[Property] public bool OnlyActivator { get; set; }
	[Property] public bool StayOut { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Hold { get; set; }
	[Property] public Doo OnBeginFade { get; set; }

	[Sync( SyncFlags.FromHost )] PlayerController Viewer { get; set; }
	[Sync( SyncFlags.FromHost )] TimeSince? Started { get; set; }

	PlayerController _activator;
	GameObject _overlay;
	Panel _tint;

	void IMapOutputs.Wire( Func<string, bool, Doo> output ) => OnBeginFade = output( "OnBeginFade", true );

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) =>
		input.Equals( "Fade", StringComparison.OrdinalIgnoreCase ) ? this.Call( nameof( Fade ), MapInputs.User( hasUser ) ) : null;

	public void Fade( GameObject user )
	{
		if ( !Networking.IsHost ) return;
		var player = user?.GetComponentInParent<PlayerController>();
		var viewer = OnlyActivator ? player : null;
		if ( !OnlyActivator || viewer.IsValid() )
		{
			foreach ( var other in Scene.GetAllComponents<MapFade>() )
				if ( !OnlyActivator || other.Viewer == viewer ) other.Stop();
			_activator = player;
			Viewer = viewer;
			Started = 0;
		}
		if ( OnBeginFade is not null ) RunDoo( OnBeginFade, context => context.SetArgument( "user", user ) );
	}

	public void Stop()
	{
		Started = null;
		Viewer = null;
		_activator = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Started is not { } age ) return;
		// A death trigger may set a long hold until the next spawn.
		if ( (_activator is not null && !_activator.IsValid()) || (!StayOut && age >= Duration + Hold) )
			Stop();
	}

	internal float Opacity
	{
		get
		{
			if ( Started is not { } age ) return 0;
			if ( !StayOut && age >= Duration + Hold ) return 0;
			// Fade in holds the colour before revealing the scene. Fade out
			// reaches full opacity first, then holds it.
			if ( FadeIn && age < Hold ) return Tint.a;
			var t = Duration > 0 ? Math.Clamp( ((float)age - (FadeIn ? Hold : 0)) / Duration, 0, 1 ) : 1;
			return Tint.a * (FadeIn ? 1 - t : t);
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless ) return;
		var alpha = Opacity;
		if ( alpha <= 0 || (OnlyActivator && (!Viewer.IsValid() || Viewer.IsProxy)) )
		{
			Clear();
			return;
		}

		if ( !_overlay.IsValid() )
		{
			_overlay = new GameObject( true, "Map fade" );
			_overlay.NetworkMode = NetworkMode.Never;
			_overlay.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var screen = _overlay.AddComponent<ScreenPanel>();
			screen.ZIndex = 10000;
			_tint = screen.AddOverlay();
			_tint.Style.BackgroundColor = Tint.WithAlpha( 1 );
		}
		_tint.Style.Opacity = alpha;
	}

	void Clear()
	{
		if ( !_overlay.IsValid() ) return;
		_overlay.Destroy();
		_overlay = null;
		_tint = null;
	}

	protected override void OnDisabled() => Clear();
}
