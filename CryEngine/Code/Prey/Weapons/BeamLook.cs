using System;
using System.Threading.Tasks;
using Sandbox;
using Prey.Effects;

namespace Prey;

/// <summary>
/// What the Q-Beam's ray looks like: a hot core that billows as it rushes along, two thin waves that wind around it, and a
/// green haze about it all. Its pictures are the game's own.
/// </summary>
internal sealed class BeamLook
{
	const string Pictures = "textures/arkeffects/temporary/laserwiggle_02";
	static readonly Vector3 Hot = new( 0.86f, 1, 0.42f ), Green = new( 0.1f, 1, 0.12f ), Lime = new( 0.55f, 1, 0.2f );

	EffectDrawing drawing;
	EffectLook core, thin, haze;
	bool asked;

	/// <summary>Has its pictures made ready, if they aren't yet.</summary>
	public async Task Prepare( PreyGameMount host )
	{
		if ( asked || Application.IsHeadless )
			return;
		asked = true;
		var effects = host.Effects;
		(core, thin, haze) = (await effects.Plain( Pictures + "core.dds" ), await effects.Plain( Pictures + "thin.dds" ), await effects.Plain( "textures/arkeffects/glows/baseglow_01.dds" ));
	}

	/// <summary>Draws it as it is now.</summary>
	/// <param name="age">For how many seconds it has been on.</param>
	public void Draw( Scene scene, Material material, Vector3 from, Vector3 to, float age )
	{
		if ( core is null || thin is null || !scene.Camera.IsValid() )
			return;
		drawing ??= new EffectDrawing( scene.SceneWorld, material );
		drawing.Begin();
		// It's thin to begin with
		float grows = 0.06f + 0.94f * Math.Clamp( age / 0.2f, 0, 1 ), flickers = 0.92f + 0.08f * MathF.Sin( age * 61 ) * MathF.Sin( age * 37 );
		var eye = scene.Camera.WorldPosition;
		if ( haze is not null )
			Strip( haze, from, to, eye, 0.16f * grows, 0, 0, 0, 0, Lime * 0.5f * flickers, age, true );
		Strip( thin, from, to, eye, 0.105f * grows, 0.42f, -7, 0.05f, 0, Green * 3.4f, age );
		Strip( thin, from, to, eye, 0.075f * grows, 0.55f, -10, 0.06f, 0.5f, Lime * 3.2f, age );
		Strip( core, from, to, eye, 0.062f * grows * flickers, 0.45f, -9, 0.015f, 0.25f, Hot * 5, age );
		drawing.Finish();
	}

	/// <param name="wide">Half as wide as it is, in metres.</param>
	/// <param name="repeats">How often its picture does in a metre, and how many times a second it passes by.</param>
	/// <param name="waves">How far it sways, in metres.</param>
	void Strip( EffectLook look, Vector3 from, Vector3 to, Vector3 eye, float wide, float repeats, float rate, float waves, float apart, Vector3 light, float age, bool plain = false )
	{
		var along = to - from;
		float length = along.Length;
		if ( length < 2 )
			return;
		along /= length;
		// Closer together where it's near, as it's seen best there
		int pieces = Math.Clamp( (int)(length / Space.Metre * 3), 6, 70 );
		var up = Vector3.Cross( along, MathF.Abs( along.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
		EffectCorner left = default, right = default;
		for ( int i = 0; i <= pieces; i++ )
		{
			float so = MathF.Pow( i / (float)pieces, 1.5f ), far = so * length / Space.Metre;
			// It has to come out of the barrel, and to end at one spot
			float open = Math.Clamp( 0.3f + far * 0.7f, 0, 1 ), ends = Math.Clamp( (1 - so) * length / Space.Metre * 2, 0, 1 );
			float sways = waves * (open - 0.3f) * ends * Space.Metre;
			var at = from + along * so * length;
			if ( sways > 0 )
				at += up * MathF.Sin( far * 5 - age * 31 + apart * 6 ) * sways + Vector3.Cross( up, along ) * MathF.Cos( far * 4.3f - age * 27 + apart * 6 ) * sways;
			var side = Vector3.Cross( (at - eye).Normal, along ).Normal * wide * open * Space.Metre;
			float v = plain ? 0.5f : far * repeats + age * rate * repeats + apart;
			var corner = new EffectCorner
			{
				Color = new Vector4( 0, 0, 0, plain ? ends : 1 ), Glow = new Vector4( light.x, light.y, light.z, 0 ),
				Clip = new Vector4( 0, 1, 0, 0 ), Kind = new Vector4( 1, 1, 0, 0 ),
			};
			var a = corner with { Position = at - side, Where = new Vector4( 0, v, 0, 0 ) };
			var b = corner with { Position = at + side, Where = new Vector4( 1, v, 0, 0 ) };
			if ( i > 0 )
				drawing.Add( look, left, right, b, a );
			(left, right) = (a, b);
		}
	}

	public void Remove()
	{
		drawing?.Remove();
		drawing = null;
	}
}
