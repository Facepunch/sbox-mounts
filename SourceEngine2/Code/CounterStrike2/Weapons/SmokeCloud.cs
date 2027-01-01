using Sandbox;
using System;
using static SourceEngine2.CounterStrike2.SmokeGrid;

namespace SourceEngine2.CounterStrike2;

[Hide]
public sealed class SmokeCloud : Component
{
	const float BloomDelay = 1f / 3;
	const float Lifetime = 22;
	// CS2 fades the spent canister by 56 alpha units per second.
	const float CanisterFadeStart = 12.5f;
	const float CanisterFadeDuration = 255f / 56;

	[Sync( SyncFlags.FromHost )] TimeSince Age { get; set; }
	[Sync( SyncFlags.FromHost )] byte Offset { get; set; }

	SmokeGrid grid;
	Texture volume;
	ModelRenderer canister;
	ModelRenderer renderer;
	byte[] pixels;
	float[] refill;
	bool disturbed;

	internal static void Create( ModelRenderer grenade, byte offset )
	{
		var go = new GameObject( false, "Smoke" ) { WorldTransform = grenade.WorldTransform };
		go.AddComponent<ModelRenderer>().Model = grenade.Model;
		var cloud = go.AddComponent<SmokeCloud>();
		cloud.Age = 0;
		cloud.Offset = offset;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	internal static bool Contains( Scene scene, Vector3 point )
	{
		foreach ( var cloud in scene.GetAll<SmokeCloud>() )
			if ( cloud.grid?.Contains( point ) == true ) return true;
		return false;
	}

	protected override void OnStart()
	{
		grid = new SmokeGrid( Scene, WorldPosition );
		grid.Fill( Offset );
		grid.Step();
		if ( Application.IsHeadless || Application.IsDedicatedServer ) return;

		canister = GetComponent<ModelRenderer>();
		pixels = new byte[Count];
		volume = Texture.CreateVolume( Side, Side, Side, ImageFormat.I8 ).WithData( pixels ).Finish();
		// The journal grid is world-aligned regardless of how the canister landed.
		var box = new GameObject( GameObject, false, "Smoke Volume" ) { NetworkMode = NetworkMode.Never, WorldRotation = Rotation.Identity };
		renderer = box.AddComponent<ModelRenderer>();
		renderer.Model = Model.Cube;
		renderer.MaterialOverride = Material.Load( "mount://cs2/materials/dev/smoke_volume.vmat" );
		renderer.Attributes.Set( "SmokeBounds", new Vector4( WorldPosition, Diameter ) );
		renderer.Attributes.Set( "SmokeDensity", volume );
		UpdateTime();
		Upload( true );
		box.Enabled = true;
	}

	void UpdateTime()
	{
		float age = Age;
		if ( age > CanisterFadeStart && canister.Enabled )
		{
			float alpha = 1 - (age - CanisterFadeStart) / CanisterFadeDuration;
			if ( alpha <= 0 ) canister.Enabled = false;
			else canister.Tint = Color.White.WithAlpha( alpha );
		}

		renderer.Attributes.Set( "SmokeTime", new Vector3( age, Math.Clamp( age - BloomDelay, 0, 1 ), Math.Clamp( (Lifetime - age) / 3, 0, 1 ) ) );
	}

	internal static void Disperse( Scene scene, Line segment, bool explosion = false )
	{
		// Trilinear filtering reaches a cell diagonal from the shot, but only
		// one cell along any axis, including at the point of impact.
		float radius = explosion ? 172 : Size * MathF.Sqrt( 3 );
		var bounds = new BBox( segment.Start, segment.Start ).AddPoint( segment.End ).Grow( explosion ? radius : Size );
		foreach ( var cloud in scene.GetAll<SmokeCloud>() )
		{
			if ( cloud.volume is null || segment.Distance( cloud.WorldPosition ) > Diameter + radius ) continue;
			foreach ( int i in cloud.grid.Cells )
			{
				var point = cloud.grid.Position( i );
				if ( !bounds.Contains( point ) ) continue;
				float d = segment.SqrDistance( point ) / (radius * radius);
				if ( d >= 1 ) continue;
				cloud.refill ??= new float[Count];
				// Keep every contributing sample clear until the bullet tunnel starts closing.
				float duration = explosion ? 2 * (1 - d) : 0.25f - 0.1f * d;
				cloud.refill[i] = Math.Max( cloud.refill[i], duration );
				cloud.disturbed = true;
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( Age >= Lifetime )
		{
			if ( Networking.IsHost ) GameObject.Destroy();
			else if ( volume is not null ) UpdateTime();
			return;
		}

		bool changed = grid.Frame * Interval <= Age;
		while ( grid.Frame * Interval <= Age ) grid.Step();
		if ( volume is null ) return;
		UpdateTime();
		if ( changed || disturbed ) Upload( changed );
	}

	void Upload( bool resize )
	{
		var bounds = new BBox( WorldPosition, WorldPosition );
		disturbed = false;
		foreach ( int i in grid.Cells )
		{
			float value = grid.Density( i );
			if ( resize && value > 0 ) bounds = bounds.AddPoint( grid.Position( i ) );
			if ( refill?[i] > 0 )
			{
				value *= Math.Max( 0, 1 - refill[i] * 10 );
				refill[i] -= Time.Delta;
				disturbed = true;
			}
			pixels[i] = (byte)(Math.Min( 1, value ) * 255);
		}
		volume.Update3D( pixels, 0, 0, 0, Side, Side, Side );

		// Limit the ray march to occupied cells plus the texture filtering margin.
		if ( !resize ) return;
		bounds = bounds.Grow( Size );
		renderer.WorldPosition = bounds.Center;
		renderer.WorldScale = bounds.Size / Model.Cube.Bounds.Size;
		renderer.Attributes.Set( "SmokeCenter", bounds.Center );
		renderer.Attributes.Set( "SmokeExtent", bounds.Size * 0.5f );
	}

	protected override void OnDestroy() => volume?.Dispose();
}
