using System;
using System.Linq;
using Sandbox;
using Prey.Formats;
using Prey.Textures;

namespace Prey;

/// <summary>A body whose strands thin out until there's nothing of it, or that comes to be the same way.</summary>
internal sealed class Thinning
{
	readonly SkinnedModelRenderer renderer;
	readonly Material[] skins;
	readonly float[] least;

	Thinning( SkinnedModelRenderer renderer, int count ) => (this.renderer, skins, least) = (renderer, new Material[count], new float[count]);

	/// <summary>Gives it skins of its own. Null when it has nothing on yet.</summary>
	public static Thinning Of( SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() || renderer.Model is not { } model )
			return null;
		var its = model.Materials.ToArray();
		var made = new Thinning( renderer, its.Length );
		for ( int i = 0; i < its.Length; i++ )
		{
			if ( its[i] is not { } skin || !skin.IsValid() || skin.CreateCopy() is not { } copy )
				continue;
			copy.SetFeature( "F_ALPHA_TEST", 1 );
			made.least[i] = TyphonMaterial.CutOf( skin );
			copy.Set( "g_flAlphaTestReference", made.least[i] );
			made.skins[i] = copy;
			renderer.Materials.SetOverride( i, copy );
		}
		return made;
	}

	/// <param name="gone">From 0 to 1.</param>
	public void Set( float gone )
	{
		float eased = gone * gone * (3 - 2 * gone);
		for ( int i = 0; i < skins.Length; i++ )
			skins[i]?.Set( "g_flAlphaTestReference", MathX.Lerp( least[i], 0.995f, eased ) );
	}

	/// <summary>It has its own skin again.</summary>
	public void End()
	{
		if ( !renderer.IsValid() )
			return;
		for ( int i = 0; i < skins.Length; i++ )
			renderer.Materials.SetOverride( i, null );
	}
}

public sealed partial class Typhon
{
	// ---- There, and not there

	Thinning thins;
	float thinFrom, thinTo, thinLasts;
	TimeSince thinning;

	/// <summary>It comes to be, or goes, over so many seconds. Every machine by itself.</summary>
	void Fade( bool appears, float lasts )
	{
		if ( Application.IsDedicatedServer || !Renderer.IsValid() )
			return;
		float now = thins is null ? appears ? 1 : 0 : Thinned;
		thins ??= Thinning.Of( Renderer );
		(thinFrom, thinTo, thinLasts) = (now, appears ? 0 : 1, lasts);
		thinning = 0;
		thins?.Set( now );
	}

	float Thinned => MathX.Lerp( thinFrom, thinTo, Math.Clamp( thinning / MathF.Max( thinLasts, 0.01f ), 0, 1 ) );
	bool Fading => thins is not null && thinning < thinLasts;

	void UpdateFade()
	{
		if ( thins is null )
			return;
		// Its remains thin out on their own
		if ( thinning >= thinLasts || deathShown )
		{
			thins.End();
			thins = null;
			return;
		}
		thins.Set( Thinned );
	}

	// ---- A Weaver's shield

	/// <summary>The shell that a Weaver has about it, which can't be seen but while its shield is up.</summary>
	const string ShellFile = "objects/characters/aliens/weaver/weaver01.mtl", ShellGlow = "textures/arkeffects/noise/wavynoisetiled_add_01_dif.dds";
	const float ShellRises = 0.7f, ShellBreaks = 0.25f;

	Material guard;
	int shellAt = -1;
	bool shellUp;
	TimeSince shellTurned;

	void ShowShell( bool up )
	{
		shellUp = up;
		shellTurned = 0;
		if ( !up || Application.IsDedicatedServer || guard is not null || PreyGameMount.Current is not { } host || !Renderer.IsValid() )
			return;
		var its = Renderer.Model.Materials.ToArray();
		shellAt = Array.FindIndex( its, x => x is not null && TyphonMaterial.IsShell( x ) );
		if ( shellAt < 0 || host.UseTexture( host.ReadTexture( $"{ShellGlow}|shell", () => Shimmer( host ) ) ) is not { } shimmer )
			return;
		guard = Material.Create( "prey_weaver_shield", "shaders/complex.shader" );
		guard.Set( "g_tColor", shimmer );
		guard.Set( "g_tNormal", Defaults.Matte );
		guard.Set( "g_tAmbientOcclusion", Defaults.White );
		guard.Set( "g_tMetalness", Defaults.Black );
		guard.Set( "g_flMetalness", 0f );
		guard.Set( "g_vColorTint", new Vector3( 1, 0.62f, 0.2f ) );
		guard.SetFeature( "F_TRANSLUCENT", 1 );
		guard.SetFeature( "F_RENDER_BACKFACES", 1 );
		guard.SetFeature( "F_SELF_ILLUM", 1 );
		guard.Set( "g_tSelfIllumMask", Defaults.White );
		guard.Set( "g_vSelfIllumTint", new Vector3( 1, 0.6f, 0.16f ) );
		guard.Set( "g_flSelfIllumScale", 1f );
		guard.Set( "g_flSelfIllumAlbedoFactor", 0f );
		// As the game has it run along the body
		guard.Set( "g_vTexCoordScale", new Vector2( 1.5f, 0.15f ) );
		guard.Set( "g_vTexCoordScrollSpeed", new Vector2( 0.06f, 0.5f ) );
		guard.Set( "g_flOpacityScale", 0f );
	}

	/// <summary>The pattern that runs over it, which is as clear as it's dark.</summary>
	static TextureData Shimmer( PreyGameMount host )
	{
		if ( Pixels.From( DdsFile.Read( host.Files.Read, ShellGlow, 512 ) ) is not { } waves )
			return null;
		for ( int i = 0; i < waves.Data.Length; i += 4 )
		{
			waves.Data[i + 3] = Math.Max( waves.Data[i], Math.Max( waves.Data[i + 1], waves.Data[i + 2] ) );
			waves.Data[i] = waves.Data[i + 1] = waves.Data[i + 2] = 255;
		}
		var data = waves.EncodeSurface( out int mips, false );
		return new TextureData( $"{ShellGlow}_shell", ImageFormat.BC7, waves.Width, waves.Height, mips, data );
	}

	void UpdateShield()
	{
		if ( guard is null || !Renderer.IsValid() )
			return;
		float there = shellUp ? Math.Clamp( shellTurned / ShellRises, 0, 1 ) : 1 - Math.Clamp( shellTurned / ShellBreaks, 0, 1 );
		if ( there <= 0 && !shellUp || deathShown )
		{
			Renderer.Materials.SetOverride( shellAt, null );
			guard = null;
			return;
		}
		// Brighter for a moment as it rises, and as it breaks
		float flares = shellUp ? MathF.Max( 0, 1 - MathF.Abs( shellTurned - ShellRises ) * 2.5f ) : 1.4f;
		guard.Set( "g_flOpacityScale", there * (0.34f + 0.05f * MathF.Sin( Time.Now * 3.1f ) + 0.4f * flares) );
		guard.Set( "g_flSelfIllumBrightness", 0.6f + 1.4f * flares );
		Renderer.Materials.SetOverride( shellAt, guard );
	}

	// ---- A cystoid that's about to go off

	/// <summary>How hot it runs, from 0 to 1: the nearer it is to whom it's after.</summary>
	[Sync( SyncFlags.FromHost )] public float Heat { get; private set; }

	const float HeatsFrom = 7 * Space.Metre;
	TimeUntil nextHeat;
	float hot;
	Material[] embers;
	PointLight ember;

	void UpdateHeat()
	{
		if ( Kind?.Suicidal != true )
			return;
		if ( Networking.IsHost && nextHeat )
		{
			nextHeat = 0.15f;
			var foe = Playable ? null : FindTarget();
			Heat = foe.IsValid() ? MathF.Round( Math.Clamp( 1 - (MiddleOf( foe ) - Middle).Length / HeatsFrom, 0, 1 ) * 8 ) / 8 : 0;
		}
		if ( Application.IsDedicatedServer || !Renderer.IsValid() )
			return;
		hot = MathX.Lerp( hot, Heat, Math.Clamp( Time.Delta * 8, 0, 1 ) );
		if ( hot < 0.02f )
		{
			if ( ember.IsValid() )
				ember.Enabled = false;
			return;
		}
		if ( embers is null )
		{
			var its = Renderer.Model.Materials.ToArray();
			embers = new Material[its.Length];
			for ( int i = 0; i < its.Length; i++ )
			{
				if ( its[i] is null || !TyphonMaterial.Lit( its[i] ) || its[i].CreateCopy() is not { } copy )
					continue;
				embers[i] = copy;
				Renderer.Materials.SetOverride( i, copy );
			}
			var go = new GameObject( Renderer.GameObject, true, "ember" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			ember = go.AddComponent<PointLight>();
			ember.Shadows = false;
			ember.Radius = 110;
		}
		// It beats faster the closer it gets
		float beat = 0.65f + 0.35f * MathF.Sin( Time.Now * MathX.Lerp( 5, 26, hot ) );
		foreach ( var skin in embers )
		{
			skin?.Set( "g_flSelfIllumBrightness", 1 + 3.5f * hot * beat );
			skin?.Set( "g_vSelfIllumTint", new Vector3( 1, MathX.Lerp( 0.9f, 0.5f, hot ), MathX.Lerp( 0.76f, 0.12f, hot ) ) );
		}
		ember.Enabled = !deathShown;
		ember.LightColor = new Color( 1, 0.5f, 0.12f ) * (2.4f * hot * beat);
	}
}
