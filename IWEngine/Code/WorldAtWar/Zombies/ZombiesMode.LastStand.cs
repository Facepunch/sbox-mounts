namespace IWEngine.WorldAtWar;

// What it looks and sounds like to be down, and to help someone who is
public sealed partial class ZombiesMode
{
	const float HelpFacing = 0.4f, IconHeight = 45, MarkEdge = 60, CallTime = 3.5f, BarWidth = 160, BarHeight = 8;
	const float WatchDistance = 110, WatchHeight = 72;

	PlayerController _helping;
	float _dark;

	/// <summary>Whether this player can't use weapons for a moment.</summary>
	bool IsBusy( PlayerController player ) => IsOut( player ) || Phase == RoundPhase.Over && IsDown( player ) || _helping.IsValid() || IsHandling( player );

	/// <summary>Someone has a bottle in their hands.</summary>
	static bool IsHandling( PlayerController player ) => IsDrinking( player ) || HandsView.IsBusy( player );

	/// <summary>Someone nearby who needs help, in front of the player.</summary>
	PlayerController FindFallen( PlayerController me )
	{
		if ( Bleeding.Count == 0 || IsDown( me ) || IsHandling( me ) ) return null;
		var facing = me.EyeTransform.Forward.WithZ( 0 ).Normal;
		return Alive( Scene ).Where( x => CanHelp( me, x ) && ((x.WorldPosition - me.WorldPosition).WithZ( 0 ) is var way) && (way.Length < 20 || Vector3.Dot( way.Normal, facing ) > HelpFacing) )
			.OrderBy( x => x.WorldPosition.Distance( me.WorldPosition ) ).FirstOrDefault();
	}

	/// <summary>Help for as long as the key is held.</summary>
	/// <returns>Whether the key is taken.</returns>
	bool ReadHelp( PlayerController me )
	{
		var fallen = FindFallen( me );
		bool holds = Input.Down( UseKey ) || Input.Down( "use" ), helps = fallen is not null && holds;
		var wanted = helps ? fallen : null;
		if ( wanted != _helping )
		{
			_helping = wanted;
			Help( me, wanted );
		}
		return fallen is not null && holds;
	}

	const float CrawlSpeed = 35;
	float? _duckSpeed;

	/// <summary>Those who have their hands full can't do anything else with them, and those on the ground stay low.</summary>
	void HoldFire()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || Me is not { } me ) return;
		HoldTraveler( me );
		HoldRider( me );
		if ( IsDown( me ) )
		{
			_duckSpeed ??= me.DuckedSpeed;
			me.DuckedSpeed = IsOut( me ) || Phase == RoundPhase.Over ? 0 : CrawlSpeed;
			Input.SetAction( "duck", true );
			foreach ( var key in new[] { "jump", "run" } ) Input.SetAction( key, false );
		}
		else if ( _duckSpeed is { } speed )
		{
			me.DuckedSpeed = speed;
			_duckSpeed = null;
		}
		if ( !IsBusy( me ) ) return;
		foreach ( var key in new[] { "attack1", "attack2", "reload" } ) Input.SetAction( key, false );
		if ( IsHandling( me ) ) Input.SetAction( "run", false );
	}

	/// <summary>Those who are out look over the shoulder of someone who isn't.</summary>
	void Watch()
	{
		if ( Scene.IsEditor || !IsOut( Me ) || !Scene.Camera.IsValid() || Alive( Scene ).FirstOrDefault( x => !IsOut( x ) ) is not { } friend ) return;
		var look = Rotation.From( friend.EyeAngles.WithPitch( Math.Clamp( friend.EyeAngles.pitch, -20, 40 ) ) );
		var from = friend.WorldPosition + Vector3.Up * WatchHeight;
		var hit = Scene.Trace.Ray( from, from - look.Forward * WatchDistance ).Radius( 4 ).IgnoreDynamic().WithoutTags( "player", "trigger", "ragdoll", "playerclip" ).Run();
		(Scene.Camera.WorldPosition, Scene.Camera.WorldRotation) = (hit.EndPosition, look);
	}

	void DrawDowns( Painter hud, GameMount mount, PlayerController me, float unit )
	{
		var id = IdOf( me );
		// It gets darker the longer nobody comes
		bool down = Bleeding.TryGetValue( id, out float left ) && left >= 0;
		_dark = MathX.Lerp( _dark, down ? 0.35f + 0.4f * (1 - left / BleedTime) : 0, MathF.Min( 1, RealTime.Delta * 4 ) );
		if ( _dark > 0.02f )
		{
			var screen = new Rect( 0, 0, Screen.Width, Screen.Height );
			Shade( hud, screen, new Color( 0.12f, 0, 0 ).WithAlpha( _dark * 0.45f ) );
			Redden( hud, mount, _dark );
		}

		foreach ( var fallen in Alive( Scene ) )
		{
			if ( fallen == me || !Bleeding.TryGetValue( IdOf( fallen ), out float time ) || time < 0 ) continue;
			var color = Helpers.ContainsKey( IdOf( fallen ) ) ? Color.White : Color.Lerp( new Color( 1, 0.1f, 0 ), new Color( 1, 0.8f, 0.1f ), time / BleedTime );
			var place = MarkAt( fallen.WorldPosition + Vector3.Up * IconHeight, MarkEdge * unit );
			Write( hud, mount, "Revive", place.x, place.y, 24 * unit, color, 0.5f );
		}

		float y = Screen.Height * 0.7f, size = 26 * unit;
		if ( IsOut( me ) ) Write( hud, mount, "You will be back in the next round", Screen.Width / 2, y, size, Color.White, 0.5f );
		else if ( down && GetsUp( me ) )
		{
			Write( hud, mount, "Quick Revive is getting you up", Screen.Width / 2, y - 20 * unit, size, Color.White, 0.5f );
			DrawBar( hud, y, unit, 1 - HealthOf( me ).Left / AloneTime );
		}
		else if ( Helpers.TryGetValue( id, out var helper ) && Find( helper ) is { } friend ) Write( hud, mount, $"{NameOf( friend )} is reviving you", Screen.Width / 2, y, size, Color.White, 0.5f );
		else if ( _helping.IsValid() && Helpers.GetValueOrDefault( IdOf( _helping ) ) == id )
		{
			_shownHelp = MathF.Max( Helped.GetValueOrDefault( IdOf( _helping ) ), _shownHelp + RealTime.Delta / (Has( me, Perk.QuickRevive ) ? QuickReviveTime : ReviveTime) );
			Write( hud, mount, $"Reviving {NameOf( _helping )}", Screen.Width / 2, y - 20 * unit, size, Color.White, 0.5f );
			DrawBar( hud, y, unit, _shownHelp );
			return;
		}
		else if ( FindFallen( me ) is { } near ) Press( hud, mount, ClassicRules ? UseKey : "use", $" to revive {NameOf( near )}", y, unit, "Hold " );
		else if ( _call is { } call && call.Since < CallTime ) Write( hud, mount, $"{call.Name} needs to be revived", Screen.Width / 2, y, size, Color.White.WithAlpha( MathF.Min( 1, CallTime - call.Since ) ), 0.5f );
		_shownHelp = 0;
	}

	static void DrawBar( Painter hud, float y, float unit, float full )
	{
		var bar = new Rect( Screen.Width / 2 - BarWidth / 2 * unit, y, BarWidth * unit, BarHeight * unit );
		Shade( hud, bar.Grow( 2 * unit ), Color.Black.WithAlpha( 0.7f ) );
		Shade( hud, bar with { Width = bar.Width * Math.Clamp( full, 0, 1 ) }, Color.White );
	}

	float _shownHelp;

	/// <summary>Where on the screen something is, or the nearest edge when it's out of sight.</summary>
	Vector2 MarkAt( Vector3 place, float edge )
	{
		var camera = Scene.Camera;
		var way = camera.WorldRotation.Inverse * (place - camera.WorldPosition);
		var middle = new Vector2( Screen.Width, Screen.Height ) / 2;
		float scale = (camera.FovAxis == CameraComponent.Axis.Horizontal ? middle.x : middle.y) / Held.HalfTan( camera.FieldOfView );
		var off = new Vector2( -way.y, -way.z ) * scale / MathF.Max( MathF.Abs( way.x ), 1 );
		// Things behind go to the side that is the shortest way to turn
		if ( way.x < 0 ) off = new Vector2( way.y > 0 ? -Screen.Width : Screen.Width, Math.Clamp( -off.y, 0, middle.y / 2 ) );
		return new Vector2( Math.Clamp( middle.x + off.x, edge, Screen.Width - edge ), Math.Clamp( middle.y + off.y, edge, Screen.Height - edge ) );
	}
}
