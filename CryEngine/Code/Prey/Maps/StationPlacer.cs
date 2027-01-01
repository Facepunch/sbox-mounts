using System;
using System.Linq;
using Sandbox;

namespace Prey.Maps;

/// <summary>
/// Somebody choosing where Talos I goes, on their own machine. They see its hologram from outside and turn about it, or stay in their own
/// eyes, and what they walk with moves it. Everyone else sees where they have it.
/// </summary>
[Hide]
public sealed class StationPlacer : Component, ICameraModifier, PlayerController.IEvents
{
	StationShip ship;
	PlayerController player;
	StandsStill still;
	BaseInventoryItem held;
	bool overview = true, moved, sized;
	Angles look = new( 18, 0, 0 );
	float away = 1;
	Vector3 sent, seen;
	float sentYaw;
	TimeSince sinceSent, age;

	public Vector3 Spot { get; private set; }
	public float Yaw { get; private set; }

	/// <summary>How fast it goes in inches a second and turns in degrees, and how much of that there is with Run and Walk.</summary>
	const float Speed = 5200, Turns = 40, Fast = 4, Slow = 0.08f;

	internal static StationPlacer Begin( StationShip ship )
	{
		if ( ship.Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy ) is not { } player )
			return null;
		var go = new GameObject( player.GameObject, false, "Talos I placer" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var made = go.AddComponent<StationPlacer>();
		(made.ship, made.player) = (ship, player);
		made.look = new Angles( 14, player.EyeAngles.yaw, 0 );
		if ( ship.Version > 0 )
			(made.Spot, made.Yaw, made.moved) = (ship.Spot, ship.Yaw, true);
		else
			made.Suggest();
		made.seen = made.Spot;
		go.Enabled = true;
		made.still = StandsStill.Make( player );
		made.PutAway();
		return made;
	}

	/// <summary>Ahead of them in the sky, with all of the map below it.</summary>
	void Suggest()
	{
		var size = ship.Pack.Size;
		sized = ship.Pack.Shape is not null;
		var ahead = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		float half = MathF.Max( size.Size.x, size.Size.y ) / 2;
		var middle = player.WorldPosition + ahead * (half * 1.15f + 2500);
		float top = player.WorldPosition.z;
		for ( int x = -3; x <= 3; x++ )
		{
			for ( int y = -3; y <= 3; y++ )
			{
				var at = middle + new Vector3( x, y, 0 ) * half * 0.3f;
				var hit = Scene.Trace.Ray( at.WithZ( player.WorldPosition.z + 16000 ), at.WithZ( player.WorldPosition.z - 6000 ) ).IgnoreDynamic().Run();
				if ( hit.Hit && !hit.StartedSolid )
					top = MathF.Max( top, hit.HitPosition.z );
			}
		}
		// Its nose is towards them
		(Spot, Yaw) = (middle.WithZ( top - size.Mins.z + 700 ), MathF.Round( (player.EyeAngles.yaw + 180) / 15 ) * 15);
	}

	protected override void OnStart()
	{
		age = 0;
		sinceSent = 1;
	}

	/// <summary>None of what they press does anything else for now.</summary>
	void PlayerController.IEvents.PreInput()
	{
		if ( player.IsValid() && Time.Now > putAway + 0.5f )
			PutAway();
	}

	float putAway;

	/// <summary>They have it in their hands again once they're done.</summary>
	void PutAway()
	{
		if ( player.GetComponent<BaseInventoryComponent>() is not { ActiveItem: { } item } inventory )
			return;
		held ??= item;
		putAway = Time.Now;
		if ( Networking.IsHost )
			inventory.ForceHolster();
		else
			inventory.Switch( null, true );
	}

	void TakeOut()
	{
		if ( held.IsValid() && player.IsValid() && player.GetComponent<BaseInventoryComponent>() is { ActiveItem: null } inventory )
			inventory.Switch( held );
		held = null;
	}

	protected override void OnUpdate()
	{
		if ( !player.IsValid() || !ship.IsValid() )
		{
			End();
			return;
		}
		if ( !sized && !moved && ship.Pack?.Shape is not null )
		{
			Suggest();
			seen = Spot;
		}

		float wheel = Input.MouseWheel.y;
		Input.MouseWheel = default;
		if ( wheel != 0 )
			away = Math.Clamp( away * MathF.Pow( 0.88f, wheel ), 0.12f, 4 );
		var turn = Input.AnalogLook;
		if ( overview )
			look = new Angles( Math.Clamp( look.pitch + turn.pitch, -85, 85 ), look.yaw + turn.yaw, 0 );
		else
			player.EyeAngles = new Angles( Math.Clamp( player.EyeAngles.pitch + turn.pitch, -89, 89 ), player.EyeAngles.yaw + turn.yaw, 0 );

		float share = Input.Down( "Run" ) ? Fast : Input.Down( "Walk" ) ? Slow : 1;
		var along = Rotation.FromYaw( overview ? look.yaw : player.EyeAngles.yaw );
		var way = Input.AnalogMove.ClampLength( 1 );
		var goes = along * way.WithZ( 0 ) + Vector3.Up * ((Input.Down( "Jump" ) ? 1 : 0) - (Input.Down( "Duck" ) ? 1 : 0));
		float turns = (Input.Down( "Use" ) ? 1 : 0) - (Input.Down( "Reload" ) ? 1 : 0);
		if ( !goes.IsNearZeroLength || turns != 0 )
		{
			moved = true;
			Spot += goes * Speed * share * Time.Delta;
			Yaw = (Yaw + turns * Turns * MathF.Min( share, 2.5f ) * Time.Delta) % 360;
		}
		if ( Input.Pressed( "Flashlight" ) )
		{
			overview = !overview;
			Input.Clear( "Flashlight" );
		}
		seen = Vector3.Lerp( seen, Spot, 1 - MathF.Exp( -Time.Delta * 12 ) );

		if ( sinceSent > 0.06f && (sent.Distance( Spot ) > 0.5f || MathF.Abs( MathX.DeltaDegrees( sentYaw, Yaw ) ) > 0.05f || sinceSent > 1) )
		{
			(sinceSent, sent, sentYaw) = (0, Spot, Yaw);
			ship.Ask( Spot, Yaw );
		}
		// Not with the same click that has spawned it
		if ( age > 0.4f && Input.Pressed( "attack1" ) )
		{
			Hear( "Play_UI_Inventory_Stacks_Confirm" );
			ship.Settle( Spot, Yaw );
			End();
			return;
		}
		if ( age > 0.4f && Input.Pressed( "attack2" ) )
		{
			Hear( "Play_UI_Inventory_Menu_Out" );
			ship.GiveUp();
			End();
			return;
		}
		foreach ( var button in new[] { "attack1", "attack2", "Reload", "Use", "Drop", "SlotNext", "SlotPrev" } )
			Input.Clear( button );
		DrawHelp();
	}

	void Hear( string sound ) => TyphonSpot.Leave( Scene, Scene.Camera.WorldPosition, new[] { sound } );

	/// <summary>What there is of the map below the station's lowest part.</summary>
	float floor;
	TimeSince sinceFloor = 10;
	Vector3 floorAt;

	/// <summary>There's nothing up there to go by, so a line shows where below it is, and there's a sign for where they stand.</summary>
	void DrawPlace( CameraComponent camera )
	{
		if ( ship.Pack is not { Shape: not null } pack )
			return;
		var hud = camera.Hud;
		var low = Spot.WithZ( Spot.z + pack.Size.Mins.z );
		if ( sinceFloor > 0.2f && floorAt.Distance( low ) > 5 )
		{
			(sinceFloor, floorAt) = (0, low);
			var hit = Scene.Trace.Ray( low.WithZ( Spot.z + pack.Size.Maxs.z ), low.WithZ( player.WorldPosition.z - 6000 ) ).IgnoreDynamic().WithoutTags( "player" ).Run();
			floor = hit.Hit && !hit.StartedSolid ? hit.HitPosition.z : player.WorldPosition.z;
		}
		var blue = new Color( 0.45f, 0.85f, 1, 0.7f );
		var from = camera.PointToScreenPixels( low, out bool behind );
		var to = camera.PointToScreenPixels( low.WithZ( floor ), out bool alsoBehind );
		float high = low.z - floor;
		if ( !behind && !alsoBehind )
		{
			hud.DrawLine( from, to, 2, blue );
			hud.DrawCircle( to, 10, blue );
			hud.DrawText( high >= 0 ? $"{high / Space.Metre:0} m above the ground" : $"{-high / Space.Metre:0} m into the ground, which will be in its rooms there", 15, high >= 0 ? Color.White : new Color( 1, 0.5f, 0.35f ), to + new Vector2( 16, 0 ), TextFlag.LeftCenter );
		}
		var you = camera.PointToScreenPixels( player.WorldPosition + Vector3.Up * 40, out behind );
		if ( overview && !behind )
		{
			// Mostly they're below what's in view
			you = new Vector2( Math.Clamp( you.x, 24, Screen.Width - 190 ), Math.Clamp( you.y, 24, Screen.Height - 24 ) );
			hud.DrawCircle( you, 12, new Color( 1, 0.75f, 0.2f, 0.9f ) );
			hud.DrawText( $"You, {player.WorldPosition.WithZ( 0 ).Distance( Spot.WithZ( 0 ) ) / Space.Metre:0} m away", 15, Color.White, you + new Vector2( 16, 0 ), TextFlag.LeftCenter );
		}
	}

	protected override void OnPreRender()
	{
		// From this far away there'd be nothing but the map's fog to be seen
		if ( overview && Scene?.SceneWorld is { } world )
			world.GradientFog.Enabled = false;
	}

	void DrawHelp()
	{
		if ( Scene.Camera is not { } camera )
			return;
		DrawPlace( camera );
		var hud = camera.Hud;
		float x = 40, y = Screen.Height * 0.28f;
		var blue = new Color( 0.45f, 0.85f, 1 );
		hud.DrawRect( new Rect( x - 18, y - 28, 470, 304 ), Color.Black.WithAlpha( 0.45f ) );
		hud.DrawText( "TALOS I", 30, blue, new Vector2( x, y ), TextFlag.LeftCenter );
		hud.DrawText( ship.Pack is { Ready: false } pack ? pack.Shape is null ? $"Reading the station's outside ({pack.Done * 100:0}%). Its size is shown by the time that it's done" : $"{ship.Loading}. You can put it somewhere already" : "Ready", 15, Color.White.WithAlpha( 0.75f ), new Vector2( x, y += 28 ), TextFlag.LeftCenter );
		y += 10;
		foreach ( var line in new[] { "W A S D: move it", "Space, Ctrl: up, down", "E, R: turn it", "Shift, Alt: faster, finer", "Mouse, wheel: look around it, nearer or farther", overview ? "F: see it from where you stand" : "F: see it from outside", "Left mouse: put it here", ship.Version > 0 ? "Right mouse: leave it where it was" : "Right mouse: don't" } )
			hud.DrawText( line, 17, Color.White, new Vector2( x, y += 26 ), TextFlag.LeftCenter );
	}

	int ICameraModifier.CameraOrder => 900;

	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		view.ZFar = MathF.Max( view.ZFar, 250000 );
		if ( !overview || Scene.Camera != camera || !ship.IsValid() || ship.Pack is not { } pack )
			return;
		var turn = look.ToRotation();
		var middle = seen + Rotation.FromYaw( Yaw ) * pack.Size.Center;
		float far = pack.Size.Size.Length * 0.8f * away;
		view.Position = middle - turn.Forward * far;
		view.Rotation = turn;
	}

	internal void End()
	{
		still?.End();
		still = null;
		TakeOut();
		if ( IsValid )
			DestroyGameObject();
	}

	protected override void OnDestroy()
	{
		still?.End();
		still = null;
	}
}
