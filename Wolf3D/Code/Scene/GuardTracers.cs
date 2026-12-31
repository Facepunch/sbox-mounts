using Sandbox;
using System;
using System.Collections.Generic;
using static Wolf3D.ClassicMap;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	[Property] public Color BulletColor { get; set; }
	[Property] public Color FlashColor { get; set; }
	[ConVar( "wolf3d_npc_tracers" )] public static bool Tracers { get; set; } = true;

	readonly record struct Shot( Vector3 Start, Vector3 End, float Length, float Fired, int Slot );
	readonly List<Shot> shots = new( 8 );
	readonly PointLight[] flashes = new PointLight[32];
	readonly float[] fired = new float[32];
	SceneCustomObject batch;
	Material beam;
	Vertex[] squares;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Gunfire( Vector3 origin, Vector3 end, int kind )
	{
		if ( !Tracers || !Graphics.IsAvailable ) return;
		const float ratio = Height / 72 / 1.388625f;
		var flat = (end - origin).WithZ( 0 );
		var start = origin + Vector3.Up * (Height / 2 + 4 * ratio);
		var def = DosWorld.Profile( (DosWorld.Kind)kind );
		if ( ((DosWorld.Kind)kind is DosWorld.Kind.Trans or DosWorld.Kind.DeathKnight or DosWorld.Kind.Hans or DosWorld.Kind.Gretel or DosWorld.Kind.Hitler or DosWorld.Kind.HitlerReal) && flat.LengthSquared > 1 )
		{
			var shift = Vector3.Cross( flat.Normal, Vector3.Up ) * (def.Side * ratio);
			start += Vector3.Up * (def.Up * ratio);
			if ( (DosWorld.Kind)kind == DosWorld.Kind.Hitler )
			{
				DrawBullet( start + shift - Vector3.Up * (30 * ratio), end, false );
				DrawBullet( start - shift - Vector3.Up * (30 * ratio), end, false );
				start -= Vector3.Up * (12 * ratio);
			}
			DrawBullet( start + shift, end, false );
			DrawBullet( start - shift, end, false );
			return;
		}
		if ( flat.LengthSquared > 1 )
			start += (Vector3.Up * def.Up + Vector3.Cross( flat.Normal, Vector3.Up ) * def.Side) * ratio;

		DrawBullet( start, end, false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayerShot( GameObject shooter, Vector3 start, Vector3 end )
	{
		if ( !Tracers || !Graphics.IsAvailable || !shooter.IsValid() ) return;
		var p = shooter.GetComponent<PlayerController>();
		if ( p.IsValid() && !p.IsProxy && !p.ThirdPerson ) return;
		// As in cl_init.lua, only player origins follow the local voxel model.
		// Keep the host endpoint, NPC origins and fallback for holstered weapons.
		if ( p.IsValid() && p.GetComponent<BaseInventoryComponent>()?.ActiveItem is WolfGun gun )
			start = gun.RenderedMuzzle( start );
		DrawBullet( start, end, p.IsValid() && !p.IsProxy );
	}

	void DrawBullet( Vector3 start, Vector3 end, bool own )
	{
		PrepareShots();
		batch.RenderingEnabled = true;
		if ( own )
		{
			shots.Add( new( start, end, start.Distance( end ), Time.Now, -1 ) );
			return;
		}
		int cursor = 0;
		while ( cursor < 31 && flashes[cursor].IsValid() && flashes[cursor].Enabled ) cursor++;
		var light = flashes[cursor];
		if ( !light.IsValid() )
		{
			var go = new GameObject( GameObject, true, "Guard muzzle flash" );
			go.NetworkMode = NetworkMode.Never;
			light = flashes[cursor] = go.AddComponent<PointLight>();
			light.Shadows = false;
			light.LightColor = FlashColor * 3;
		}
		light.WorldPosition = start;
		light.Radius = 200;
		light.Enabled = true;
		shots.Add( new( start, end, start.Distance( end ), Time.Now, cursor ) );
		fired[cursor] = Time.Now;
	}

	void PrepareShots()
	{
		if ( batch.IsValid() ) return;
		batch = new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = DrawShots, RenderingEnabled = false };
		batch.Bounds = new BBox( WorldPosition - 4, WorldPosition + new Vector3( Tile * 64, Tile * 64, Height + 4 ) );
		squares = new Vertex[41 * 6];
		beam = Material.Create( "wolf3d/guardshot", "shaders/wolf3d.shader" );
		var c = BulletColor;
		beam.Set( "Color", Texture.Create( 1, 1 ).WithPixelSource( data =>
		{
			data[0] = (byte)MathF.Round( c.r * 255 );
			data[1] = (byte)MathF.Round( c.g * 255 );
			data[2] = (byte)MathF.Round( c.b * 255 );
			data[3] = 255;
		} ).Finish() );
	}

	protected override void OnUpdate()
	{
		ServiceMusic();
		ServiceCompletion();
		if ( shots.Count == 0 ) return;
		for ( int i = shots.Count - 1; i >= 0; i-- )
		{
			var shot = shots[i];
			float age = Time.Now - shot.Fired;
			var light = shot.Slot < 0 ? null : flashes[shot.Slot];
			if ( light.IsValid() && light.Enabled && fired[shot.Slot] == shot.Fired )
			{
				if ( age >= 0.06f ) light.Enabled = false;
				else light.Radius = 200 - 2000 * age;
			}
			if ( age >= 0.06f && age * 5000 >= shot.Length ) shots.RemoveAt( i );
		}
		if ( shots.Count == 0 && batch.IsValid() ) batch.RenderingEnabled = false;
	}

	// FirstPersonTracerDrawLimit, with the same 8-unit exclusion sphere.
	static float Limit( Shot s, Vector3 dir, Vector3 eye )
	{
		if ( s.Slot < 0 || s.End.DistanceSquared( eye ) > 24 * 24 ) return s.Length;
		var offset = eye - s.Start;
		float along = Vector3.Dot( offset, dir );
		float sq = MathF.Max( 0, offset.LengthSquared - along * along );
		if ( sq >= 64 ) return s.Length;
		float entry = along - MathF.Sqrt( 64 - sq );
		return entry < 0 ? (offset.LengthSquared < 64 ? 0 : s.Length) : MathF.Min( s.Length, entry );
	}

	void DrawShots( SceneObject obj )
	{
		var right = Graphics.CameraRotation.Right;
		var up = Graphics.CameraRotation.Up;
		foreach ( var s in shots )
		{
			float head = (Time.Now - s.Fired) * 5000;
			if ( head >= s.Length || s.Length <= 0 ) continue;
			var dir = (s.End - s.Start) / s.Length;
			float tail = MathF.Max( 0, head - 80 );
			head = MathF.Min( head, Limit( s, dir, Graphics.CameraPosition ) );
			int count = 0;
			for ( int k = (int)MathF.Ceiling( MathF.Min( head, tail ) / 2 ); k <= MathF.Floor( head / 2 ); k++ )
			{
				var p = s.Start + dir * (k * 2);
				squares[count++] = new Vertex( p - right - up );
				squares[count++] = new Vertex( p + right - up );
				squares[count++] = new Vertex( p + right + up );
				squares[count++] = new Vertex( p - right - up );
				squares[count++] = new Vertex( p + right + up );
				squares[count++] = new Vertex( p - right + up );
			}
			if ( count > 0 ) Graphics.Draw( squares.AsSpan(), count, beam );
		}
	}

	protected override void OnDestroy()
	{
		beforeUpdate?.Dispose();
		beforeFixed?.Dispose();
		foreach ( var npc in foreign )
			if ( npc.IsValid() ) ClearHostility( npc );
		foreign.Clear();
		if ( Scene.IsValid() )
		{
			var listeners = new System.Collections.Generic.List<WolfGunfireListener>();
			Scene.GetAll( listeners );
			foreach ( var listener in listeners )
				if ( listener.World == this ) listener.Destroy();
		}
		StopMusic();
		batch?.Delete();
		batch = null;
		shots.Clear();
	}
}
