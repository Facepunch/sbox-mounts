using Sandbox;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

internal static class EmitterColor
{
	public static void Apply( ParticleEffect effect, UnrealParticleEmitter layer, float lifetime, bool sprite )
	{
		ApplyFade( effect, layer, lifetime );
		if ( !layer.UseColorScale || layer.Colors is not { Length: > 0 } keys ) return;
		// RGB-only color scales leave every alpha byte at zero, including on alpha-blended smoke.
		bool hasAlpha = layer.DrawStyle is 1 or 4 && System.Array.Exists( keys, key => (key.Bgra >> 24) != 0 );
		var gradient = new Gradient();
		foreach ( var key in keys )
		{
			uint c = key.Bgra;
			// The sprite renderer multiplies its texture by a linear tint. UE2 stores display-space bytes.
			gradient.AddColor( key.Time, Color32.FromRgb( c ).ToColor( srgb: sprite ) );
			if ( hasAlpha ) gradient.AddAlpha( key.Time, (c >> 24) / 255f );
		}
		if ( layer.ColorScaleRepeats > 0 && keys.Length > 1 )
		{
			var repeated = new Gradient();
			foreach ( var (time, source) in EmitterCurve.Repeat( gradient.Colors, k => k.Time, layer.ColorScaleRepeats ) )
			{
				var color = gradient.Evaluate( source );
				repeated.AddColor( time, color.WithAlpha( 1 ) );
				if ( hasAlpha ) repeated.AddAlpha( time, color.a );
			}
			gradient = repeated;
		}

		effect.ApplyColor = true;
		effect.Gradient = new() { Type = ParticleGradient.ValueType.Gradient, GradientA = gradient };
	}

	static void ApplyFade( ParticleEffect effect, UnrealParticleEmitter layer, float lifetime )
	{
		if ( lifetime <= 0 ) return;
		float rise = layer.FadeIn ? layer.FadeInEnd / lifetime : 0;
		float fall = layer.FadeOut ? (layer.FadeOutStart / lifetime).Clamp( 0, 1 ) : 1;
		if ( rise <= 0 && fall >= 1 ) return;

		var curve = new Curve();
		void Key( float time, float alpha ) => curve.AddPoint( new Curve.Frame( time, alpha ) { Mode = Curve.HandleMode.Linear } );
		Key( 0, rise > 0 ? 0 : 1 );
		if ( rise > fall )
		{
			// Where the rising and falling ramps intersect, both have the same opacity.
			float peak = rise / (rise + 1 - fall);
			if ( peak < 1 ) Key( peak, peak / rise );
		}
		else
		{
			if ( rise > 0 && rise < 1 ) Key( rise, 1 );
			if ( fall > rise && fall < 1 ) Key( fall, 1 );
		}
		Key( 1, fall < 1 ? 0 : rise > 1 ? 1 / rise : 1 );
		effect.ApplyAlpha = true;
		effect.Alpha = new() { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = curve };
	}
}
