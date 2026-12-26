using System;

namespace Respawn.R5;

/// <summary>
/// 1:1 Apex Legends zipline &amp; zip rail network with native s&amp;box <see cref="LineRenderer"/> rope physics.
/// Supports smooth magnetic pull-in, authentic horizontal/vertical/rail speeds, superjump &amp; zip-dancing
/// (up to 3 mid-air re-grabs), crouch drop-off, vertical shaft top-ledge vaulting, 360-degree free aim while
/// riding, real preloaded Miles 1P attach/loop/detach sounds, dynamic rope sag under rider weight + spring twang,
/// and an always-visible Apex interaction prompt.
/// </summary>
[Title( "Apex Zipline Network" ), Category( "Respawn" ), Hide]
public sealed class ApexZiplineNetwork : Component
{
	public sealed class LineData
	{
		public Vector3[] Points { get; set; } = [];
		public bool IsZiprail { get; set; }
		public bool IsVertical { get; set; }
		public bool IsJumpTower { get; set; }
		public float SpeedScale { get; set; } = 1f;
		public float AutoDetachDistance { get; set; } = 90f;
		public float MountReverseDistance { get; set; } = 160f;
		public bool PushOffInDirectionX { get; set; }
		public float Width { get; set; } = 2f;

		// Optional s&box LineRenderer rope for dynamic zipline sag / twang / wind sway.
		public LineRenderer RopeRenderer { get; set; }

		// Runtime cached geometry & dynamic rope state (not serialized).
		internal Vector3 BBoxMin;
		internal Vector3 BBoxMax;
		internal float[] CumLen;
		internal float TotalLen;
		internal bool BoundsReady;
		internal List<Vector3> DynamicPoints;
		internal float TwangAmplitude;
		internal float TwangPhase;
		internal float TwangCenterFrac;
		internal float RiderSagFrac;
		internal float RiderSagAmount;
	}

	[Property] public List<LineData> Lines { get; set; } = [];

	private static PlayerController _globalRider;
	public static bool IsPlayerRiding( PlayerController player ) => player.IsValid() && _globalRider == player;

	// Active ride state
	private PlayerController _rider;
	private LineData _activeLine;
	private float _dist;
	private int _dir = 1;
	private float _currentSpeed;
	private float _targetSpeed;
	private Vector3 _lastTangent;
	private Vector3 _attachBlendOffset;
	private float _attachElapsed;
	private bool _wasGroundedOnAttach;
	private Vector3 _verticalBackOffset;
	private TimeSince _sinceAttach;
	private TimeSince _sinceDetach = 10f;
	private int _airRegrabCount;

	// Saved PlayerController state restored cleanly on detach
	private bool _savedUseInputControls = true;
	private bool _savedBodyGravity = true;
	private bool _savedBodyMotion = true;
	private float _savedCameraFov = 90f;
	private bool _hasSavedFov;
	private float _currentFovBoost;

	// Pending 1-tick launch confirmation so waking Body.MotionEnabled never drops detach velocity
	private PlayerController _pendingLaunchPlayer;
	private Vector3 _pendingLaunchVel;
	private int _pendingLaunchTicks;

	// Nearby prompt target
	private LineData _nearbyLine;
	private float _nearbyAlong;
	private PlayerController _promptPlayer;
	private bool _promptRiding;
	private bool _promptNearby;

	// Active looping Miles handles
	private List<SoundHandle> _loopHandles;

	// Authentic Apex Legends zipline/ziprail tuning
	private const float ZiplineBaseSpeed = 600f;
	private const float VerticalZiplineSpeed = 540f;
	private const float ZiprailMinSpeed = 940f;
	private const float GrabRadius = 120f;
	private const float AttachPullDuration = 0.11f;
	private const float SuperjumpWindow = 0.19f;
	private const float RegrabCooldown = 0.18f;
	private const int MaxAirRegrabs = 3;

	private static Texture _cachedZiplineRopeTex;
	private bool _ropesTextured;

	protected override void OnStart()
	{
		// Preload real 1P Miles sounds so the very first grab has zero decode delay.
		ApexMilesPlayer.Preload(
		[
			"player_zipline_attach",
			"player_zipline_loop",
			"player_zipline_detach",
			"Player_Ziprail_Attach",
			"Player_Ziprail_Loop",
			"Player_Ziprail_Detach",
		] );
		ApplyZiplineRopeTextures();
	}

	private void ApplyZiplineRopeTextures()
	{
		if ( _ropesTextured || Application.IsDedicatedServer || Lines is null || Lines.Count == 0 )
			return;
		var tex = GetOrBuildZiplineRopeTexture();
		if ( !tex.IsValid() )
			return;
		// Match the map's actual lighting (bright golden on day maps, cool dim moonlit on night maps)
		// without LineRenderer's un-probed N*L shader turning the entire underside of every rope pitch black.
		var ropeTint = ComputeSceneRopeTint();

		foreach ( var line in Lines )
		{
			if ( line.IsZiprail || !line.RopeRenderer.IsValid() )
				continue;
			var lr = line.RopeRenderer;
			lr.Color = ropeTint;
			lr.CastShadows = false;
			lr.Lighting = false;
#pragma warning disable CS0618
			lr.Texturing = lr.Texturing with
			{
				Texture = tex,
				WorldSpace = true,
				UnitsPerTexture = 9f,
			};
#pragma warning restore CS0618
		}
		_ropesTextured = true;
	}

	private Color ComputeSceneRopeTint()
	{
		if ( !Scene.IsValid() )
			return new Color( 0.92f, 0.90f, 0.86f );
		var sun = Scene.GetAllComponents<DirectionalLight>().FirstOrDefault( l => l.IsValid() && l.Enabled );
		if ( !sun.IsValid() )
			return new Color( 0.85f, 0.85f, 0.85f );
		var lc = sun.LightColor;
		var luma = 0.2126f * lc.r + 0.7152f * lc.g + 0.0722f * lc.b;
		if ( luma < 0.75f )
		{
			// Night map: subtle cool moonlight tint so ziplines blend into night skies cleanly
			var k = Math.Clamp( 0.34f + luma * 0.35f, 0.30f, 0.62f );
			return new Color( k * 0.86f, k * 0.92f, k * 1.05f );
		}
		// Day map: softly tinted by sun color so braided yellow cable stays crisp & naturally lit
		var maxC = MathF.Max( lc.r, MathF.Max( lc.g, MathF.Max( lc.b, 0.001f ) ) );
		var normSun = new Color( lc.r / maxC, lc.g / maxC, lc.b / maxC );
		return Color.Lerp( Color.White, normSun, 0.28f ) * 0.92f;
	}

	private static Texture GetOrBuildZiplineRopeTexture()
	{
		if ( _cachedZiplineRopeTex.IsValid() )
			return _cachedZiplineRopeTex;
		if ( Sandbox.Mounting.Directory.Get( "r5" ) is not ApexMount mount || mount.Assets is not { } assets )
			return null;
		var mat = assets.LoadMaterial( "cable/zipline_w_shadows_fog", "respawn/r5/materials/cable/zipline_w_shadows_fog.vmat" )
			?? assets.LoadMaterial( "cable/zipline", "respawn/r5/materials/cable/zipline.vmat" );
		var src = mat?.GetTexture( "g_tColor" );
		if ( !src.IsValid() || src.Width <= 0 || src.Height <= 0 )
			return null;
		try
		{
			// LineRenderer (FaceMode.Cylinder) maps U (x) around the rope circumference and V (y) along the rope length,
			// which matches Apex's native cable/zipline (64x128) orientation directly (no 90-degree rotation).
			// Bake soft seamless 360-degree cylindrical wrap shading across U (x) only so ropes look round with zero lengthwise striping.
			var w = src.Width;
			var h = src.Height;
			var px = src.GetPixels();
			if ( px is null || px.Length < w * h )
				return src;
			var shaded = new byte[w * h * 4];
			for ( var y = 0; y < h; y++ )
			{
				for ( var x = 0; x < w; x++ )
				{
					var c = px[y * w + x];
					var uAngle = (x + 0.5f) / w * MathF.PI * 2f;
					// Smooth seamless wrap lighting around circumference (0.72 shaded side -> 1.04 sunlit side)
					var wrap = 0.88f + 0.16f * MathF.Sin( uAngle );
					var dstIdx = (y * w + x) * 4;
					shaded[dstIdx] = (byte)Math.Clamp( (int)MathF.Round( c.r * wrap ), 0, 255 );
					shaded[dstIdx + 1] = (byte)Math.Clamp( (int)MathF.Round( c.g * wrap ), 0, 255 );
					shaded[dstIdx + 2] = (byte)Math.Clamp( (int)MathF.Round( c.b * wrap ), 0, 255 );
					shaded[dstIdx + 3] = 255;
				}
			}
			_cachedZiplineRopeTex = Texture.Create( w, h ).WithData( shaded ).Finish();
			return _cachedZiplineRopeTex;
		}
		catch
		{
			return src;
		}
	}

	protected override void OnDestroy()
	{
		ForceCleanupRide();
	}

	protected override void OnDisabled()
	{
		ForceCleanupRide();
	}

	private void ForceCleanupRide()
	{
		StopLoopAudio();
		_pendingLaunchTicks = 0;
		_pendingLaunchPlayer = null;
		if ( _rider.IsValid() )
		{
			RestorePlayerState( _rider );
			if ( _globalRider == _rider )
				_globalRider = null;
		}
		_activeLine = null;
		_rider = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( _pendingLaunchTicks <= 0 )
			return;
		_pendingLaunchTicks--;
		var p = _pendingLaunchPlayer;
		if ( _pendingLaunchTicks <= 0 )
			_pendingLaunchPlayer = null;
		if ( !p.IsValid() || _activeLine is not null || IsPlayerRiding( p ) )
			return;

		p.PreventGrounding( 0.22f );
		p.GroundObject = null;
		if ( p.Body.IsValid() )
			p.Body.Velocity = _pendingLaunchVel;
	}

	protected override void OnUpdate()
	{
		_promptRiding = false;
		_promptNearby = false;
		_promptPlayer = null;

		if ( Lines is null || Lines.Count == 0 )
			return;
		if ( !_ropesTextured )
			ApplyZiplineRopeTextures();

		var player = Scene.GetAllComponents<PlayerController>().FirstOrDefault( p => p.IsValid() && !p.IsProxy );
		if ( !player.IsValid() )
		{
			UpdateDynamicRopes( Time.Delta );
			return;
		}
		_promptPlayer = player;

		// Reset mid-air zip-dance regrab counter whenever the player lands on solid ground.
		if ( _activeLine is null && player.IsOnGround )
			_airRegrabCount = 0;

		if ( _activeLine is not null && !_rider.IsValid() )
			ForceCleanupRide();

		if ( _activeLine is not null && _rider == player )
		{
			UpdateRideFrame( player, Time.Delta );
			UpdateDynamicRopes( Time.Delta );
			if ( _activeLine is not null )
				_promptRiding = true;
			return;
		}

		// Smoothly relax any remaining speed FOV boost back to normal after detaching.
		UpdateCameraFov( 0f, Time.Delta );

		// If the player is already riding another zipline network (e.g. a spawned Jump Tower), stay idle.
		if ( IsPlayerRiding( player ) )
		{
			UpdateDynamicRopes( Time.Delta );
			return;
		}

		// Find nearest grab-eligible zipline/ziprail for native Sandbox interaction prompt & instant E-grab.
		_nearbyLine = FindBestLine( player, out _nearbyAlong );
		if ( _nearbyLine is not null && _sinceDetach >= RegrabCooldown && (_airRegrabCount < MaxAirRegrabs || player.IsOnGround) )
		{
			_promptNearby = true;
			if ( Input.Pressed( "use" ) )
			{
				AttachToLine( player, _nearbyLine, _nearbyAlong );
				if ( _activeLine is not null )
				{
					_promptNearby = false;
					_promptRiding = true;
				}
			}
		}

		UpdateDynamicRopes( Time.Delta );
	}

	protected override void OnPreRender()
	{
		if ( _promptRiding && _activeLine is not null && _rider.IsValid() )
		{
			var duckKey = (Input.GetButtonOrigin( "Duck" ) ?? "CTRL").ToUpperInvariant();
			SandboxHudBridge.SetInteractionHint(
				Scene,
				new Component.IPressable.Tooltip( "Jump off", "north", $"{duckKey} to drop" ),
				"jump" );
		}
		else if ( _promptNearby && _nearbyLine is not null && _promptPlayer.IsValid() && _promptPlayer.Tooltips.Count == 0 )
		{
			var title = _nearbyLine.IsZiprail ? "Ride zip rail" : "Use zipline";
			SandboxHudBridge.SetInteractionHint(
				Scene,
				new Component.IPressable.Tooltip( title, "cable", null ),
				_promptPlayer.UseButton );
		}
	}

	private void AttachToLine( PlayerController player, LineData line, float along )
	{
		EnsureLineMetrics( line );
		if ( line.TotalLen < 16f )
			return;

		SampleLine( line.Points, line.CumLen, along, out var railPos, out var tangent );
		var look = player.EyeTransform.Forward;
		var lookFlat = look.WithZ( 0 );
		if ( lookFlat.LengthSquared > 1e-4f ) lookFlat = lookFlat.Normal;
		else lookFlat = Vector3.Forward;

		// Authentic Apex direction selection
		if ( line.IsVertical )
		{
			// Ensure we know which end is top vs bottom.
			var zDelta = line.Points[^1].z - line.Points[0].z;
			var upDir = zDelta >= 0f ? 1 : -1;
			var distFromBottom = upDir > 0 ? along : line.TotalLen - along;
			var distFromTop = line.TotalLen - distFromBottom;

			if ( distFromBottom < 120f )
				_dir = upDir;
			else if ( distFromTop < 120f )
				_dir = -upDir;
			else
				_dir = player.EyeAngles.pitch < 15f ? upDir : -upDir;

			// Keep player slightly back from a vertical cable so the wire sits naturally in front of their hands.
			_verticalBackOffset = -lookFlat * 16f;
		}
		else
		{
			var reverseMargin = Math.Clamp( line.MountReverseDistance > 1f ? line.MountReverseDistance : (line.IsZiprail ? 200f : 140f), 80f, line.TotalLen * 0.45f );
			if ( along < reverseMargin )
				_dir = 1;
			else if ( line.TotalLen - along < reverseMargin )
				_dir = -1;
			else
			{
				var tanFlat = tangent.WithZ( 0 );
				if ( tanFlat.LengthSquared > 1e-4f ) tanFlat = tanFlat.Normal;
				_dir = Vector3.Dot( lookFlat, tanFlat ) >= 0f ? 1 : -1;
			}
			_verticalBackOffset = Vector3.Zero;
		}

		var travelTan = tangent * _dir;
		var scale = Math.Clamp( line.SpeedScale > 0.05f ? line.SpeedScale : 1f, 0.5f, 2.5f );
		_targetSpeed = line.IsZiprail
			? MathF.Max( ZiplineBaseSpeed * scale, ZiprailMinSpeed )
			: (line.IsVertical ? VerticalZiplineSpeed * scale : ZiplineBaseSpeed * scale);

		// Preserve player's existing velocity component along the line so grab-in feels seamless & fast!
		var curVel = player.Body.IsValid() ? player.Body.Velocity : Vector3.Zero;
		var incomingAlong = MathF.Max( 0f, Vector3.Dot( curVel, travelTan ) );
		_currentSpeed = Math.Clamp( MathF.Max( incomingAlong, _targetSpeed * 0.62f ), 320f, _targetSpeed * 1.05f );

		_wasGroundedOnAttach = player.IsOnGround;
		if ( !_wasGroundedOnAttach )
			_airRegrabCount++;

		var targetHangPos = ComputeHangPosition( railPos, line );
		_attachBlendOffset = player.WorldPosition - targetHangPos;
		if ( _attachBlendOffset.Length > GrabRadius + 24f )
			_attachBlendOffset = _attachBlendOffset.Normal * (GrabRadius + 24f);
		_attachElapsed = 0f;

		// Pause PlayerController walk/gravity/physics fight while keeping full 360-degree look & weapon fire!
		_savedUseInputControls = player.UseInputControls;
		player.UseInputControls = false;
		player.GroundObject = null;
		player.PreventGrounding( 0.25f );
		if ( player.Body.IsValid() )
		{
			_savedBodyGravity = player.Body.Gravity;
			_savedBodyMotion = player.Body.MotionEnabled;
			player.Body.Gravity = false;
			player.Body.MotionEnabled = false;
			player.Body.Velocity = travelTan * _currentSpeed;
		}

		_pendingLaunchTicks = 0;
		_pendingLaunchPlayer = null;
		_rider = player;
		_globalRider = player;
		_activeLine = line;
		var minClamp = MathF.Min( 2f, line.TotalLen * 0.05f );
		_dist = Math.Clamp( along, minClamp, MathF.Max( minClamp, line.TotalLen - minClamp ) );
		_lastTangent = travelTan;
		_sinceAttach = 0;

		// Inject a tactile rope snap/twang impulse on non-rail zipline ropes!
		if ( !line.IsZiprail && !line.IsVertical && line.RopeRenderer.IsValid() )
		{
			line.TwangCenterFrac = Math.Clamp( along / MathF.Max( line.TotalLen, 1f ), 0.05f, 0.95f );
			line.TwangAmplitude = Math.Clamp( 10f + MathF.Abs( curVel.z ) * 0.015f, 9f, 18f );
			line.TwangPhase = 0f;
			line.RiderSagFrac = line.TwangCenterFrac;
			line.RiderSagAmount = 12f;
		}

		// Play authentic 1P Miles attach + looping ride sound!
		ApexMilesPlayer.Play( line.IsZiprail ? "Player_Ziprail_Attach" : "player_zipline_attach", player.GameObject, world: false, volume: 0.95f );
		StopLoopAudio();
		_loopHandles = ApexMilesPlayer.Play(
			line.IsZiprail ? "Player_Ziprail_Loop" : "player_zipline_loop",
			player.GameObject,
			world: false,
			volume: line.IsZiprail ? 0.72f : 0.65f,
			pitch: 1f,
			loop: true,
			stillActive: () => _activeLine == line );
	}

	private void UpdateRideFrame( PlayerController player, float dt )
	{
		if ( dt <= 0f )
			return;

		// 1. Check Jump / Crouch / Use detach inputs
		var wantJump = Input.Pressed( "jump" );
		var wantDrop = Input.Pressed( "duck" ) || (_sinceAttach > 0.22f && Input.Pressed( "use" ));
		if ( wantJump || wantDrop )
		{
			var isSuperjump = wantJump && _sinceAttach <= SuperjumpWindow && (_wasGroundedOnAttach || _airRegrabCount <= 1);
			Detach( player, jumped: wantJump, superjump: isSuperjump, reachedEnd: false );
			return;
		}

		// 2. Smooth speed ramp up to target speed (zip rails feel snappy and exhilarating!)
		var accel = _activeLine.IsZiprail ? 2200f : 1600f;
		_currentSpeed = MathF.Min( _targetSpeed, _currentSpeed + accel * dt );

		// 3. Advance along exact chord-scaled Hermite curve every render frame (144Hz butter smooth!)
		_dist += _dir * _currentSpeed * dt;
		_attachElapsed += dt;

		var endMargin = _activeLine.IsVertical
			? Math.Clamp( _activeLine.AutoDetachDistance > 1f ? _activeLine.AutoDetachDistance * 0.45f : 36f, 20f, 56f )
			: (_activeLine.IsZiprail ? 28f : Math.Clamp( _activeLine.AutoDetachDistance * 0.30f, 18f, 44f ));

		// Direction-aware endpoint check so grabbing near the starting post never kicks the player off on frame 1!
		var reachedEnd = (_dir < 0 && _dist <= endMargin) || (_dir > 0 && _dist >= _activeLine.TotalLen - endMargin);
		if ( _sinceAttach > 0.08f && reachedEnd )
		{
			_dist = Math.Clamp( _dist, 0f, _activeLine.TotalLen );
			SampleLine( _activeLine.Points, _activeLine.CumLen, _dist, out var endPos, out var endTan );
			_lastTangent = endTan * _dir;
			player.WorldPosition = ComputeHangPosition( endPos, _activeLine );
			Detach( player, jumped: true, superjump: false, reachedEnd: true );
			return;
		}

		SampleLine( _activeLine.Points, _activeLine.CumLen, _dist, out var pos, out var tangent );
		_lastTangent = tangent * _dir;

		// Apply dynamic downward rope deflection under rider's hands on horizontal ziplines!
		var ropeDeflect = Vector3.Zero;
		if ( !_activeLine.IsZiprail && !_activeLine.IsVertical && _activeLine.RopeRenderer.IsValid() )
		{
			var frac = Math.Clamp( _dist / MathF.Max( _activeLine.TotalLen, 1f ), 0f, 1f );
			_activeLine.RiderSagFrac = frac;
			var spanFactor = Math.Clamp( _activeLine.TotalLen / 600f, 0.35f, 1.35f );
			var targetSag = 12f * spanFactor * MathF.Sin( frac * MathF.PI );
			_activeLine.RiderSagAmount = MathX.Lerp( _activeLine.RiderSagAmount, targetSag, Math.Clamp( dt * 14f, 0f, 1f ) );
			ropeDeflect = Vector3.Down * _activeLine.RiderSagAmount;
		}

		// Smooth cubic ease-out pull-in over AttachPullDuration so grabbing never teleports jarringly.
		var blendT = Math.Clamp( _attachElapsed / AttachPullDuration, 0f, 1f );
		var rem = 1f - blendT;
		var easedOffset = _attachBlendOffset * (rem * rem * rem);

		var hangPos = ComputeHangPosition( pos + ropeDeflect, _activeLine ) + easedOffset;
		player.WorldPosition = hangPos;
		player.GroundObject = null;
		player.PreventGrounding( 0.15f );
		if ( player.Body.IsValid() )
			player.Body.Velocity = _lastTangent * _currentSpeed;

		// Subtle speed-based FOV sensation (+5° zipline, +10° high-speed ziprail)
		var targetFovBoost = _activeLine.IsZiprail ? 9.5f : (_activeLine.IsVertical ? 3.5f : 5.5f);
		UpdateCameraFov( targetFovBoost * Math.Clamp( _currentSpeed / MathF.Max( 1f, _targetSpeed ), 0.4f, 1f ), dt );

		// Modulate loop sound pitch subtly with speed!
		if ( _loopHandles is not null )
		{
			var pitch = Math.Clamp( 0.88f + (_currentSpeed / 1000f) * 0.24f, 0.85f, 1.20f );
			foreach ( var h in _loopHandles )
				if ( h.IsValid() ) h.Pitch = pitch;
		}
	}

	private void Detach( PlayerController player, bool jumped, bool superjump, bool reachedEnd )
	{
		var line = _activeLine;
		var wasRail = line?.IsZiprail ?? false;
		var wasVert = line?.IsVertical ?? false;

		StopLoopAudio();
		RestorePlayerState( player );

		// Inject a release twang on the zipline rope!
		if ( line is not null && !wasRail && !wasVert && line.RopeRenderer.IsValid() )
		{
			line.TwangCenterFrac = Math.Clamp( _dist / MathF.Max( line.TotalLen, 1f ), 0.05f, 0.95f );
			line.TwangAmplitude = MathF.Max( line.TwangAmplitude, jumped ? 13f : 8f );
			line.TwangPhase = 0f;
			line.RiderSagAmount = 0f;
		}

		var camFwd = Scene.Camera.IsValid() ? Scene.Camera.WorldRotation.Forward : player.EyeTransform.Forward;
		var lookFlat = camFwd.WithZ( 0f );
		if ( lookFlat.LengthSquared > 0.04f )
			lookFlat = lookFlat.Normal;
		else
		{
			lookFlat = new Angles( 0f, player.EyeAngles.yaw, 0f ).Forward.WithZ( 0f );
			lookFlat = lookFlat.LengthSquared > 1e-4f ? lookFlat.Normal : _lastTangent.WithZ( 0f ).Normal;
		}

		var horizTan = _lastTangent.WithZ( 0f );
		var hasHorizTan = horizTan.LengthSquared > 0.04f;
		var horizTanDir = hasHorizTan ? horizTan.Normal : lookFlat;
		var forwardAlign = hasHorizTan ? MathF.Max( 0f, Vector3.Dot( lookFlat, horizTanDir ) ) : 0f;

		Vector3 launchVel;
		var enterSkydive = false;
		if ( wasVert && reachedEnd && _lastTangent.z > 0.3f && line?.IsJumpTower == true )
		{
			// Redeploy Jump Tower / Evac Balloon top launch -> high boost directly into Apex Skydive Glide!
			launchVel = lookFlat * 440f + Vector3.Up * 560f;
			enterSkydive = true;
		}
		else if ( wasVert && reachedEnd && _lastTangent.z > 0.3f )
		{
			// Classic Apex vertical zipline top-ledge vault! Launches you cleanly onto the roof/platform.
			launchVel = lookFlat * 380f + Vector3.Up * 340f;
		}
		else if ( superjump )
		{
			// Signature Apex Zipline Superjump! High vertical burst + strong forward push in look direction.
			var pushSpeed = wasRail
				? MathX.Lerp( 560f, 700f, forwardAlign )
				: MathX.Lerp( 460f, 540f, forwardAlign );
			launchVel = lookFlat * pushSpeed + Vector3.Up * 440f;
		}
		else if ( jumped )
		{
			if ( reachedEnd )
			{
				// Auto-detach at the end of a horizontal zipline / zip rail: carry momentum cleanly off the anchor.
				var endSpeed = Math.Clamp( _currentSpeed * (wasRail ? 0.78f : 0.75f), 380f, wasRail ? 760f : 520f );
				var endDir = hasHorizTan
					? (Vector3.Dot( lookFlat, horizTanDir ) > -0.25f
						? (horizTanDir * 0.35f + lookFlat * 0.65f).Normal
						: horizTanDir)
					: lookFlat;
				var upBoost = wasRail ? 260f : 285f;
				var zCarry = Math.Clamp( _lastTangent.z * _currentSpeed * 0.30f, -60f, 160f );
				launchVel = endDir * endSpeed + Vector3.Up * (upBoost + zCarry);
			}
			else
			{
				// Authentic Apex mid-ride jump-off: strong forward push in the direction you are looking!
				var pushSpeed = wasRail
					? MathX.Lerp( 540f, 740f, forwardAlign )
					: MathX.Lerp( 440f, 540f, forwardAlign );
				var upBoost = wasRail ? 345f : 340f;
				var zCarry = wasVert
					? Math.Clamp( _lastTangent.z * _currentSpeed * 0.22f, -30f, 110f )
					: Math.Clamp( _lastTangent.z * _currentSpeed * 0.25f, -40f, 120f );
				launchVel = lookFlat * pushSpeed + Vector3.Up * (upBoost + zCarry);
			}
		}
		else
		{
			// Clean crouch drop-off: gentle forward carry, zero upward hop so you drop smoothly onto ledges/doors.
			var dir = hasHorizTan ? horizTanDir : lookFlat;
			launchVel = dir * Math.Clamp( _currentSpeed * 0.38f, 140f, 300f ) + Vector3.Down * 40f;
		}

		if ( jumped || superjump )
		{
			ApexGravityCannon.LaunchPlayer( player, launchVel, liftOffset: 0f );
		}
		else
		{
			player.PreventGrounding( 0.14f );
			player.GroundObject = null;
			if ( player.Body.IsValid() )
				player.Body.Velocity = launchVel;
		}

		_pendingLaunchPlayer = player;
		_pendingLaunchVel = launchVel;
		_pendingLaunchTicks = 1;

		if ( enterSkydive )
			player.Components.GetOrCreate<ApexSkydiveState>().Begin( launchVel );

		if ( _globalRider == player )
			_globalRider = null;
		_activeLine = null;
		_rider = null;
		_sinceDetach = 0;

		ApexMilesPlayer.Play( wasRail ? "Player_Ziprail_Detach" : "player_zipline_detach", player.GameObject, world: false, volume: 0.9f );
	}

	private void RestorePlayerState( PlayerController player )
	{
		player.UseInputControls = _savedUseInputControls;
		if ( player.Body.IsValid() )
		{
			player.Body.Gravity = _savedBodyGravity;
			player.Body.MotionEnabled = _savedBodyMotion;
		}
	}

	private void StopLoopAudio()
	{
		if ( _loopHandles is null )
			return;
		foreach ( var h in _loopHandles )
		{
			if ( h.IsValid() )
				h.Stop( 0.08f );
		}
		_loopHandles = null;
	}

	private void UpdateCameraFov( float targetBoost, float dt )
	{
		var cam = Scene.Camera;
		if ( !cam.IsValid() )
			return;

		if ( MathF.Abs( targetBoost ) < 0.05f && MathF.Abs( _currentFovBoost ) < 0.05f )
		{
			if ( _hasSavedFov )
			{
				cam.FieldOfView = _savedCameraFov;
				_hasSavedFov = false;
			}
			_currentFovBoost = 0f;
			return;
		}

		if ( !_hasSavedFov )
		{
			_savedCameraFov = cam.FieldOfView;
			_hasSavedFov = true;
		}

		_currentFovBoost = MathX.Lerp( _currentFovBoost, targetBoost, Math.Clamp( dt * 8f, 0f, 1f ) );
		cam.FieldOfView = _savedCameraFov + _currentFovBoost;
	}

	private Vector3 ComputeHangPosition( Vector3 railPos, LineData line )
	{
		// In Apex Legends, hands grip the cable ~14 inches above eye height (~76 inches above feet).
		if ( line.IsVertical )
			return railPos + _verticalBackOffset - Vector3.Up * 56f;
		return railPos - Vector3.Up * (line.IsZiprail ? 78f : 74f);
	}

	private LineData FindBestLine( PlayerController player, out float bestAlong )
	{
		bestAlong = 0f;
		var eye = player.EyeTransform.Position;
		var body = player.WorldPosition + Vector3.Up * 38f;
		var look = player.EyeTransform.Forward;
		LineData bestLine = null;
		var bestScore = GrabRadius * GrabRadius;

		foreach ( var line in Lines )
		{
			if ( line.Points is not { Length: >= 2 } pts )
				continue;

			EnsureLineMetrics( line );
			if ( !NearBounds( line, body, GrabRadius + 80f ) )
				continue;

			for ( var i = 0; i + 1 < pts.Length; i++ )
			{
				var a = pts[i];
				var b = pts[i + 1];
				var ab = b - a;
				var segLenSq = ab.LengthSquared;
				if ( segLenSq < 1e-4f ) continue;
				var segLen = MathF.Sqrt( segLenSq );
				var t = Math.Clamp( Vector3.Dot( eye - a, ab ) / segLenSq, 0f, 1f );
				var closest = a + ab * t;
				var dSq = MathF.Min( closest.DistanceSquared( eye ), closest.DistanceSquared( body ) );
				if ( dSq > GrabRadius * GrabRadius )
					continue;

				// Prefer the line the player is looking toward when two cables are close together.
				var toCable = (closest - eye).Normal;
				var viewBonus = Math.Clamp( Vector3.Dot( look, toCable ), -0.5f, 1f ) * 900f;
				var score = dSq - viewBonus;
				if ( score < bestScore )
				{
					bestScore = score;
					bestLine = line;
					bestAlong = line.CumLen[i] + t * segLen;
				}
			}
		}

		return bestLine;
	}

	/// <summary>
	/// Updates dynamic s&amp;box <see cref="LineRenderer"/> ropes for ziplines:
	/// rider-weight downward sag, damped spring twang after grab/jump-off, and subtle breeze sway on nearby spans.
	/// Far-away idle ropes touch zero memory and zero CPU.
	/// </summary>
	private void UpdateDynamicRopes( float dt )
	{
		if ( dt <= 0f )
			return;

		var camPos = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		var now = Time.Now;

		foreach ( var line in Lines )
		{
			if ( line.IsZiprail || line.IsVertical || !line.RopeRenderer.IsValid() || line.Points is not { Length: >= 2 } rest )
				continue;

			var isActive = line == _activeLine;
			var hasTwang = line.TwangAmplitude > 0.08f;
			var hasSag = line.RiderSagAmount > 0.08f;

			// Only apply subtle breeze sway to ropes within 1400u of the camera.
			EnsureLineMetrics( line );
			var nearCam = NearBounds( line, camPos, 1400f );

			if ( !isActive && !hasTwang && !hasSag && !nearCam )
				continue;

			if ( !isActive && hasSag )
				line.RiderSagAmount = MathX.Lerp( line.RiderSagAmount, 0f, Math.Clamp( dt * 9f, 0f, 1f ) );

			if ( hasTwang )
			{
				line.TwangPhase += dt * 19f;
				line.TwangAmplitude *= MathF.Exp( -3.6f * dt );
				if ( line.TwangAmplitude < 0.08f ) line.TwangAmplitude = 0f;
			}

			var count = rest.Length;
			line.DynamicPoints ??= new List<Vector3>( count );
			while ( line.DynamicPoints.Count < count ) line.DynamicPoints.Add( Vector3.Zero );

			var spanDir = (rest[^1] - rest[0]).WithZ( 0 );
			var perp = spanDir.LengthSquared > 1f ? new Vector3( -spanDir.y, spanDir.x, 0 ).Normal : Vector3.Right;
			var swayScale = Math.Clamp( line.TotalLen / 750f, 0.2f, 1.4f );
			var phaseSeed = (rest[0].x * 0.013f + rest[0].y * 0.017f);

			for ( var i = 0; i < count; i++ )
			{
				var p = rest[i];
				if ( i > 0 && i < count - 1 )
				{
					var u = i / (float)(count - 1);
					var endTaper = MathF.Sin( u * MathF.PI );

					// 1. Subtle wind sway on nearby spans
					var sway = nearCam ? MathF.Sin( now * 1.35f + phaseSeed + u * 2.2f ) * 1.8f * swayScale * endTaper : 0f;
					p += perp * sway;

					// 2. Physical downward sag peaked right at the rider's current hands position!
					if ( line.RiderSagAmount > 0.05f )
					{
						var distFromRider = MathF.Abs( u - line.RiderSagFrac );
						var tent = MathF.Max( 0f, 1f - distFromRider * 2.6f );
						var weightShape = tent * tent * (3f - 2f * tent);
						p.z -= line.RiderSagAmount * MathF.Max( weightShape, endTaper * 0.35f );
					}

					// 3. Damped elastic twang wave on grab & jump-off!
					if ( line.TwangAmplitude > 0.05f )
					{
						var distFromHit = MathF.Abs( u - line.TwangCenterFrac );
						var env = MathF.Exp( -distFromHit * 3.5f ) * endTaper;
						var wave = MathF.Sin( line.TwangPhase - distFromHit * 7f ) * line.TwangAmplitude * env;
						p.z += wave;
						p += perp * (wave * 0.28f);
					}
				}
				line.DynamicPoints[i] = p;
			}

			line.RopeRenderer.VectorPoints = line.DynamicPoints;
		}
	}

	private static void EnsureLineMetrics( LineData line )
	{
		if ( line.BoundsReady && line.CumLen is not null )
			return;
		var pts = line.Points;
		if ( pts is not { Length: >= 2 } )
			return;

		var min = pts[0];
		var max = pts[0];
		var cum = new float[pts.Length];
		float total = 0f;
		for ( var i = 1; i < pts.Length; i++ )
		{
			var v = pts[i];
			min = Vector3.Min( min, v );
			max = Vector3.Max( max, v );
			total += pts[i - 1].Distance( v );
			cum[i] = total;
		}
		line.BBoxMin = min;
		line.BBoxMax = max;
		line.CumLen = cum;
		line.TotalLen = total;
		line.BoundsReady = true;
	}

	private static bool NearBounds( LineData line, Vector3 p, float pad ) =>
		p.x >= line.BBoxMin.x - pad && p.x <= line.BBoxMax.x + pad
		&& p.y >= line.BBoxMin.y - pad && p.y <= line.BBoxMax.y + pad
		&& p.z >= line.BBoxMin.z - pad && p.z <= line.BBoxMax.z + pad;

	/// <summary>
	/// Chord-length-scaled C1-continuous Hermite spline evaluation — matches <c>ApexMap.AppendZiprailTube</c>
	/// 1:1 so the player's hands stay locked to the exact rail centerline with zero corner overshoot.
	/// </summary>
	internal static void SampleLine( Vector3[] pts, float[] cumLen, float dist, out Vector3 position, out Vector3 tangent )
	{
		dist = Math.Clamp( dist, 0f, cumLen[^1] );
		var seg = 0;
		while ( seg + 1 < pts.Length - 1 && cumLen[seg + 1] < dist )
			seg++;
		var segLen = MathF.Max( cumLen[seg + 1] - cumLen[seg], 1e-4f );
		var t = Math.Clamp( (dist - cumLen[seg]) / segLen, 0f, 1f );

		var a = pts[seg];
		var b = pts[seg + 1];
		var delta = b - a;
		var dCur = MathF.Max( delta.Length, 1e-4f );
		var curDir = delta / dCur;

		Vector3 dir0 = curDir;
		if ( seg > 0 )
		{
			var prev = pts[seg - 1];
			var dPrev = MathF.Max( a.Distance( prev ), 1e-4f );
			var sum = (a - prev) / dPrev + curDir;
			if ( sum.LengthSquared > 1e-6f ) dir0 = sum.Normal;
		}

		Vector3 dir1 = curDir;
		if ( seg + 2 < pts.Length )
		{
			var next = pts[seg + 2];
			var dNext = MathF.Max( next.Distance( b ), 1e-4f );
			var sum = curDir + (next - b) / dNext;
			if ( sum.LengthSquared > 1e-6f ) dir1 = sum.Normal;
		}

		var m0 = dir0 * dCur;
		var m1 = dir1 * dCur;
		var quad = delta * 3f - m0 * 2f - m1;
		var cubic = m0 + m1 - delta * 2f;

		position = a + (m0 + (quad + cubic * t) * t) * t;
		var deriv = m0 + (quad * 2f + cubic * (3f * t)) * t;
		tangent = deriv.LengthSquared > 1e-6f ? deriv.Normal : curDir;
	}
}

/// <summary>
/// Interactive Apex Legends Jump Tower / Evac Tower balloon: deploys a skyward balloon at the top of a
/// vertical zipline cable (<see cref="ApexZiplineNetwork"/>) so players can press E at the base, ride up to the
/// balloon, and automatically launch into a full steered <see cref="ApexSkydiveState"/> across any map!
/// </summary>
[Title( "Apex Jump Tower" ), Category( "Respawn" )]
public sealed class ApexJumpTower : Component
{
	[Property] public float MaxTowerHeight { get; set; } = 1450f;

	private GameObject _balloonObj;
	private SkinnedModelRenderer _balloonRenderer;
	private AnimationPlayer _balloonAnim;
	private bool _deployStarted;
	private float _towerHeight = 1200f;
	private LineRenderer _ropeRenderer;
	private ApexZiplineNetwork _zipNet;
	private Vector3 _lastRootPos;

	protected override void OnStart()
	{
		// Measure ceiling clearance so Jump Towers work smoothly both outdoors and inside tall arenas.
		var skyTrace = Scene.Trace.Ray( WorldPosition + Vector3.Up * 80f, WorldPosition + Vector3.Up * (MaxTowerHeight + 240f) )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "player", "trigger" )
			.Run();
		_towerHeight = skyTrace.Hit
			? Math.Clamp( skyTrace.Distance - 180f, 360f, MaxTowerHeight )
			: MaxTowerHeight;

		// Deploy the Evac Tower balloon high above the anchor weight
		_balloonObj = new GameObject( GameObject, true, "evac_tower_balloon" );
		_balloonObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_balloonObj.LocalPosition = Vector3.Up * _towerHeight;
		_balloonRenderer = _balloonObj.AddComponent<SkinnedModelRenderer>();
		_balloonRenderer.UseAnimGraph = false;
		var bm = _balloonObj.AddComponent<MountedModel>();
		bm.MountName = "r5";
		bm.ModelPath = "mdl/props/evac_tower_balloon/evac_tower_balloon.rmdl";
		bm.Renderer = _balloonRenderer;

		var beaconObj = new GameObject( _balloonObj, true, "evac_balloon_light" );
		beaconObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		beaconObj.LocalPosition = Vector3.Down * 64f;
		var beacon = beaconObj.AddComponent<PointLight>();
		beacon.LightColor = new Color( 0.28f, 0.78f, 1.0f ) * 8f;
		beacon.Radius = 600f;
		beacon.Shadows = false;

		// Native vertical zipline rope + rideable ApexZiplineNetwork
		var ropeObj = new GameObject( GameObject, true, "jump_tower_rope" );
		ropeObj.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_ropeRenderer = ropeObj.AddComponent<LineRenderer>();
		_ropeRenderer.UseVectorPoints = true;
		_ropeRenderer.Width = 0.75f;
		_ropeRenderer.Color = new Color( 0.96f, 0.80f, 0.24f );
		_ropeRenderer.Face = SceneLineObject.FaceMode.Cylinder;
		_ropeRenderer.Lighting = false;
		_ropeRenderer.CastShadows = false;

		_zipNet = GameObject.Components.GetOrCreate<ApexZiplineNetwork>();
		RefreshLineEndpoints();
		_lastRootPos = WorldPosition;

		ApexMilesPlayer.PlayAt( "GravityCannon_Launch", WorldPosition, 0.85f );
	}

	private void RefreshLineEndpoints()
	{
		var bot = WorldPosition + Vector3.Up * 44f;
		var top = WorldPosition + Vector3.Up * (_towerHeight - 48f);
		if ( _ropeRenderer.IsValid() )
			_ropeRenderer.VectorPoints = [bot, top];

		if ( _zipNet.IsValid() )
		{
			if ( _zipNet.Lines.Count == 0 )
			{
				_zipNet.Lines.Add( new ApexZiplineNetwork.LineData
				{
					Points = [bot, top],
					IsVertical = true,
					IsJumpTower = true,
					SpeedScale = 1.35f,
					AutoDetachDistance = 42f,
					RopeRenderer = _ropeRenderer,
				} );
			}
			else
			{
				var l = _zipNet.Lines[0];
				l.Points = [bot, top];
				l.BoundsReady = false;
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( WorldPosition.DistanceSquared( _lastRootPos ) > 4f )
		{
			_lastRootPos = WorldPosition;
			RefreshLineEndpoints();
		}

		if ( _balloonObj.IsValid() )
		{
			var bob = MathF.Sin( Time.Now * 1.4f ) * 12f;
			_balloonObj.LocalPosition = Vector3.Up * (_towerHeight + bob);
			_balloonObj.LocalRotation = Rotation.FromYaw( Time.Now * 14f );
		}

		if ( !_deployStarted && _balloonRenderer.IsValid() && _balloonRenderer.Model is { IsValid: true, IsError: false } mdl )
		{
			_deployStarted = true;
			var seqs = ModelSequences.Of( mdl );
			var deploy = seqs.Get( "evac_balloon_deploy" )?.Name ?? seqs.All.FirstOrDefault()?.Name;
			if ( !string.IsNullOrEmpty( deploy ) )
			{
				_balloonAnim = new AnimationPlayer();
				if ( _balloonAnim.Ensure( _balloonRenderer, [(deploy, false)], deploy ) )
					_balloonAnim.Play( deploy, restart: true );
			}
		}
		_balloonAnim?.Tick();
	}
}

/// <summary>
/// Authentic Apex Legends Jump Tower skydive glide state: smooth high-speed directional gliding controlled
/// by look pitch/yaw, gentle descent, subtle wind audio, and clean ground/crouch exit.
/// </summary>
[Hide]
internal sealed class ApexSkydiveState : Component
{
	private PlayerController _player;
	private bool _active;
	private TimeSince _age;

	public void Begin( Vector3 initialVel )
	{
		_player = Components.GetInAncestorsOrSelf<PlayerController>();
		_active = true;
		_age = 0;
		ApexMilesPlayer.Play( "GravityCannon_Launch", GameObject, world: false, volume: 0.9f );
	}

	protected override void OnFixedUpdate()
	{
		if ( !_active || !_player.IsValid() || !_player.Body.IsValid() )
		{
			_active = false;
			return;
		}
		if ( (_age > 0.55f && _player.IsOnGround) || _age > 24f || (_age > 0.5f && Input.Pressed( "duck" )) )
		{
			_active = false;
			return;
		}
		if ( ApexZiplineNetwork.IsPlayerRiding( _player ) )
		{
			_active = false;
			return;
		}

		// Initial launch apex climbs smoothly for the first 0.55s before transitioning into controlled skydive glide.
		if ( _age < 0.55f )
			return;

		var eyeFwd = _player.EyeTransform.Forward;
		var flatFwd = eyeFwd.WithZ( 0 );
		flatFwd = flatFwd.LengthSquared > 0.01f ? flatFwd.Normal : Vector3.Forward;

		// Looking down dives faster; looking level glides far across the map just like Apex skydiving!
		var diveFrac = Math.Clamp( -eyeFwd.z, 0f, 1f );
		var horizSpeed = MathX.Lerp( 660f, 920f, diveFrac * 0.7f );
		var sinkSpeed = MathX.Lerp( -145f, -540f, diveFrac );
		var desired = flatFwd * horizSpeed + Vector3.Up * sinkSpeed;
		_player.Body.Velocity = Vector3.Lerp( _player.Body.Velocity, desired, Math.Clamp( Time.Delta * 4.5f, 0f, 1f ) );
	}
}
