using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// Looking through something far away that the player steers: a missile, a gunship or a helicopter's gun
public sealed partial class Match
{
	const float MarkReach = 20000, StaticTime = 0.5f;
	static string[] InHandTags => ["viewmodel", "firstperson"];

	IRemoteView _remote;
	string _remoteKind;
	RealTimeSince _sinceRemote = 100, _sinceLost = 100;
	/// <summary>What everyone looked like before they glowed.</summary>
	readonly Dictionary<SkinnedModelRenderer, Material> _hot = [];
	ColorAdjustments _grey;
	Material _heat;

	IRemoteView FindRemote()
	{
		if ( Phase != MatchPhase.Play || Me is not { } me || !Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) || IsDown( me ) ) return null;
		return Scene.GetAllComponents<RemoteMissile>().FirstOrDefault( x => x.Owner == MyId && x.IsManned ) ?? (IRemoteView)Scene.GetAllComponents<Gunship>().FirstOrDefault( x => x.Owner == MyId && x.IsManned ) ?? Scene.GetAllComponents<Helicopter>().FirstOrDefault( x => x.Owner == MyId && x.IsManned );
	}

	/// <summary>Goes before everything that holds back the keys.</summary>
	void ReadRemote()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		var now = FindRemote();
		if ( now != _remote )
		{
			(_remote, _sinceRemote) = (now, 0);
			if ( now is not null ) (_remoteKind, _calling) = (now.Kind, null);
			else
			{
				_sinceLost = 0;
				Mount?.Sounds?.PlayFlat( "predator_drone_static" );
				CoolDown();
			}
		}
		if ( _remote is null || IsMenuOpen || IsInLobby ) return;
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		_remote.Steer( new( Input.AnalogLook, Input.Down( "attack1" ), Input.Pressed( "attack1" ), step ) );
	}

	Fog[] _fogs = [];

	/// <summary>After everything else that moves the camera.</summary>
	void PlaceRemote()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !Scene.Camera.IsValid() ) return;
		var camera = Scene.Camera;
		if ( !_remote.IsValid() )
		{
			if ( !_grey.IsValid() ) return;
			_grey.Destroy();
			_grey = null;
			foreach ( var tag in InHandTags ) camera.RenderExcludeTags.Remove( tag );
			foreach ( var fog in _fogs ) if ( fog.IsValid() ) fog.Enabled = true;
			_fogs = [];
			return;
		}
		camera.WorldTransform = _remote.Eye;
		// The game gives how wide it is on a 4:3 screen, and shows more to the sides on others
		float high = Held.HalfTan( _remote.Fov ) * 3 / 4;
		camera.FieldOfView = MathF.Atan( camera.FovAxis == CameraComponent.Axis.Vertical ? high : high * Screen.Width / Screen.Height ).RadianToDegree() * 2;
		foreach ( var tag in InHandTags ) camera.RenderExcludeTags.Add( tag );
		if ( !_grey.IsValid() )
		{
			_grey = camera.AddComponent<ColorAdjustments>();
			_grey.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
			// Warmth is seen through fog
			_fogs = Scene.GetAllComponents<Fog>().ToArray();
			foreach ( var fog in _fogs ) fog.Enabled = false;
			(_grey.Saturation, _grey.Contrast, _grey.Brightness) = (0, 1.25f, 0.8f);
		}
		HeatUp();
	}

	/// <summary>The living are white in the dark picture, except for those with cold blood.</summary>
	void HeatUp()
	{
		_heat ??= Material.Load( "materials/default/white.vmat" );
		foreach ( var (thing, id, _, _) in Everybody() )
		{
			if ( id == MyId || Has( id, Perks.ColdBlooded ) ) continue;
			foreach ( var part in thing.GetComponentsInChildren<SkinnedModelRenderer>() )
			{
				if ( !_hot.TryAdd( part, part.MaterialOverride ) ) continue;
				part.MaterialOverride = _heat;
			}
		}
	}

	void CoolDown()
	{
		foreach ( var (part, before) in _hot ) if ( part.IsValid() ) part.MaterialOverride = before;
		_hot.Clear();
	}

	void DrawRemote( Painter hud, GameMount mount )
	{
		if ( _remote is not { } view ) return;
		var whole = new Rect( 0, 0, Screen.Width, Screen.Height );
		var camera = Scene.Camera;
		void box( Painter hud, Vector3 at, string picture, float size )
		{
			if ( Vector3.Dot( at - camera.WorldPosition, camera.WorldRotation.Forward ) < 10 ) return;
			var spot = camera.PointToScreenPixels( at );
			size *= Unit;
			Picture( hud, picture, new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White.WithAlpha( 0.8f ) );
		}
		foreach ( var (_, id, at, _) in Everybody() )
		{
			if ( at.Distance( camera.WorldPosition ) > MarkReach ) continue;
			if ( id == MyId ) box( hud, at + Vector3.Up * 36, "hud_fofbox_self", 16 );
			else if ( !AreFoes( id, MyId ) ) box( hud, at + Vector3.Up * 36, "remotemissile_target_friendly", 14 );
			else if ( !Has( id, Perks.ColdBlooded ) ) box( hud, at + Vector3.Up * 36, view.Kind == Streak.Predator ? "remotemissile_target_hostile" : "hud_fofbox_hostile", 16 );
		}
		foreach ( var craft in Scene.GetAllComponents<SupportCraft>().Where( x => x.IsUp && x.GameObject != view.GameObject && AreFoes( x.Owner, MyId ) ) ) box( hud, craft.WorldPosition, "hud_fofbox_hostile_vehicle", 24 );
		foreach ( var name in view.Overlays )
		{
			// Sights keep their shape, what lies over the picture fills it
			bool fills = name.EndsWith( "grain" );
			float high = Screen.Height, wide = fills ? Screen.Width : high * 4 / 3;
			Picture( hud, name, new Rect( (Screen.Width - wide) / 2, 0, wide, high ), Color.White.WithAlpha( fills ? 0.35f : 0.9f ) );
		}
		if ( view.Kind == Streak.Predator ) DrawCross( hud );
		Write( hud, mount, view.Status, Screen.Width / 2, 400 * Unit, 16 * Unit, Color.White.WithAlpha( 0.8f ), 0.5f );
		if ( view.Left is { } left ) Write( hud, mount, Clock( left ), Screen.Width / 2, 424 * Unit, 16 * Unit, Color.White.WithAlpha( 0.8f ), 0.5f );
		if ( _sinceRemote < StaticTime ) Shade( hud, whole, Color.White.WithAlpha( 0.7f * (1 - _sinceRemote / StaticTime) ) );
	}

	static void DrawCross( Painter hud )
	{
		var middle = Screen.Size / 2;
		var color = Color.White.WithAlpha( 0.7f );
		float gap = 12 * Unit, end = 60 * Unit, thick = MathF.Max( 1, Unit * 0.7f );
		Shade( hud, new Rect( middle.x - end, middle.y - thick / 2, end - gap, thick ), color );
		Shade( hud, new Rect( middle.x + gap, middle.y - thick / 2, end - gap, thick ), color );
		Shade( hud, new Rect( middle.x - thick / 2, middle.y - end, thick, end - gap ), color );
		Shade( hud, new Rect( middle.x - thick / 2, middle.y + gap, thick, end - gap ), color );
	}

	void DrawLost( Painter hud )
	{
		if ( _sinceLost < StaticTime ) Picture( hud, "ac130_overlay_grain", new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( 1 - _sinceLost / StaticTime ) );
	}
}
