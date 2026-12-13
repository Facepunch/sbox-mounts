using Sandbox.Mounting;
using System;

namespace SourceEngine2;

abstract class GameMount : Source2Mount
{
	/// <summary>Resolve shared Valve shaders and preserve native shader paths.</summary>
	protected override string ResolveShader( string shader ) => shader switch
	{
		"vr_standard.vfx" or "vr_complex.vfx" => "shaders/standard.shader",
		"vr_black_unlit.vfx" => "shaders/cs2/black_unlit.shader",
		"vr_skin.vfx" => "shaders/skin.shader",
		"vr_eyeball.vfx" => "shaders/eyeball.shader",
		"vr_wireframe_hologram.vfx" => "shaders/hlvr/wireframe_hologram.shader",
		"vr_energy_field.vfx" => "shaders/hlvr/energy_field.shader",
		"vr_tarps.vfx" => "shaders/hlvr/tarp.shader",
		"vr_cilia.vfx" => "shaders/hlvr/cilia.shader",
		"vr_xen_foliage.vfx" => "shaders/hlvr/xen_foliage.shader",
		"vr_monitor.vfx" => "shaders/hlvr/monitor.shader",
		"vr_hud_panel.vfx" => "shaders/hlvr/hud_panel.shader",
		"vr_item_counter.vfx" => "shaders/hlvr/item_counter.shader",
		"vr_power_cables.vfx" => "shaders/hlvr/power_cables.shader",
		"vr_simple_markable.vfx" => "shaders/hlvr/simple_markable.shader",
		"refract.vfx" or "refract_onesided.vfx" => "shaders/source2/refract.shader",
		"vr_bloody_simple.vfx" => "shaders/hlvr/bloody_simple.shader",
		"vr_simple_2layer_parallax.vfx" => "shaders/hlvr/simple_2layer_parallax.shader",
		"vr_simple_3layer_parallax.vfx" => "shaders/hlvr/simple_3layer_parallax.shader",
		"vr_simple_2way_blend.vfx" => "shaders/hlvr/simple_2way_blend.shader",
		"vr_simple_blend_to_triplanar.vfx" or "vr_simple_blend_to_xen_membrane.vfx" => "shaders/hlvr/simple_blend_to_triplanar.shader",
		"vr_simple.vfx" => "shaders/hlvr/simple.shader",
		"vr_simple_liquid.vfx" => "shaders/cs2/simple_liquid.shader",
		"vr_glass.vfx" => "shaders/hlvr/glass.shader",
		"vr_glass_markable.vfx" => "shaders/hlvr/markable_glass.shader",
		"standard_lit.vfx" => "shaders/artifact/standard_lit.shader",
		"simple.vfx" => "shaders/simple.shader",
		"sky.vfx" => "shaders/sky.shader",
		"generic.vfx" => "shaders/source2/generic_surface.shader",
		"hero.vfx" or "hero_underlords.vfx" => "shaders/dota/hero.shader",
		"global_lit_simple.vfx" => "shaders/dota/global_lit.shader",
		"crystal.vfx" => "shaders/dota/crystal.shader",
		"multiblend.vfx" => "shaders/dota/multiblend.shader",
		"vr_unlit.vfx" or "unlit.vfx" => "shaders/unlit.shader",
		_ when shader.EndsWith( ".vfx", StringComparison.OrdinalIgnoreCase ) => "shaders/standard.shader",
		_ => shader
	};
}
