namespace IWEngine.ModernWarfare2;

// Launchers that look for something to follow, with the times and distances of the game's own scripts
public sealed partial class Gun
{
	const float StingerTime = 1, JavelinTime = 1.15f, LeastFar = 1100, MostFar = 15000, LockCircle = 65;

	GameObject _wanted;
	Vector3 _spot;
	float _found;
	bool _locked;
	RealTimeSince _sinceBeep = 10;

	bool IsJavelin => GunName == "javelin_mp";
	/// <summary>These don't leave the tube before they know where to go.</summary>
	bool NeedsLock => IsJavelin || GunName == "stinger_mp";
	bool Locks => NeedsLock || GunName == "at4_mp";
	bool MayLaunch => !NeedsLock || _locked;

	/// <summary>Look for a target in the middle of the sights, on the holder's own computer.</summary>
	void TendLock()
	{
		if ( !Locks || _aim < 0.95f || Clip1 == 0 || IsReloading || Holder is not { } holder )
		{
			ForgetLock();
			return;
		}
		var camera = Scene.Camera;
		bool inCircle( Vector3 at ) => Vector3.Dot( at - camera.WorldPosition, camera.WorldRotation.Forward ) > 10 && (camera.PointToScreenPixels( at ) - Screen.Size / 2).Length < LockCircle * Screen.Height / 480;
		bool isSeen( SupportCraft craft ) => !Scene.Trace.Ray( camera.WorldPosition, craft.WorldPosition ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run().Hit;
		bool isPrey( SupportCraft craft ) => craft.IsValid() && craft.IsUp && craft.CanBeLocked && Match.Current is { } match && match.AreFoes( Match.MyId, craft.Owner ) && inCircle( craft.WorldPosition ) && isSeen( craft );
		if ( _wanted.IsValid() )
		{
			if ( !isPrey( _wanted.GetComponent<SupportCraft>() ) ) ForgetLock();
		}
		else if ( _found > 0 && _spot != default && !inCircle( _spot ) ) ForgetLock();
		if ( !_wanted.IsValid() && Scene.GetAllComponents<SupportCraft>().Where( isPrey ).MinBy( x => x.WorldPosition.Distance( camera.WorldPosition ) ) is { } next )
		{
			ForgetLock();
			_wanted = next.GameObject;
		}
		if ( !_wanted.IsValid() && IsJavelin && _spot == default )
		{
			var hit = Scene.Trace.Ray( camera.WorldPosition, camera.WorldPosition + camera.WorldRotation.Forward * MostFar ).IgnoreGameObjectHierarchy( holder.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
			// It climbs first, so it needs room above and some way to go
			if ( hit.Hit && hit.Distance > LeastFar && !Scene.Trace.Ray( hit.HitPosition + hit.Normal * 8, hit.HitPosition + hit.Normal * 8 + Vector3.Up * 1200 ).WithTag( "world" ).WithoutTags( "trigger", "playerclip" ).Run().Hit ) _spot = hit.HitPosition;
		}
		if ( !_wanted.IsValid() && _spot == default ) return;
		_found += Time.Delta;
		bool had = _locked;
		_locked = _found >= (IsJavelin ? JavelinTime : StingerTime);
		if ( had != _locked ) _sinceBeep = 10;
		if ( _sinceBeep < (_locked ? 0.25f : 0.6f) ) return;
		_sinceBeep = 0;
		Mount?.Sounds?.PlayFlat( IsJavelin ? _locked ? "javelin_clu_lock" : "javelin_clu_aquiring_lock" : _locked ? "stinger_locked" : "stinger_locking" );
	}

	void ForgetLock() => (_wanted, _spot, _found, _locked) = (null, default, 0, false);

	/// <summary>A frame around what it looks at, which closes until it's locked.</summary>
	void DrawLock( Painter painter )
	{
		if ( !Locks || _aim < 0.95f ) return;
		if ( _wanted.IsValid() || _spot != default )
		{
			var at = _wanted.IsValid() ? _wanted.WorldPosition : _spot;
			if ( Vector3.Dot( at - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) < 10 ) return;
			var middle = Scene.Camera.PointToScreenPixels( at );
			float unit = painter.Bounds.Height / 480, box = MathX.Lerp( 60, 26, Math.Clamp( _found / (IsJavelin ? JavelinTime : StingerTime), 0, 1 ) ) * unit, arm = box * 0.4f, thin = MathF.Max( 2, 1.5f * unit );
			painter.Fill = _locked ? new Color( 1, 0.15f, 0.1f, 0.95f ) : new Color( 0.65f, 1, 0.65f, 0.85f );
			foreach ( var (x, y) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) } )
			{
				float cx = middle.x + x * box, cy = middle.y + y * box;
				painter.Rect( new Rect( x < 0 ? cx : cx - arm, cy, arm, thin ) );
				painter.Rect( new Rect( cx, y < 0 ? cy : cy - arm, thin, arm ) );
			}
		}
	}
}
