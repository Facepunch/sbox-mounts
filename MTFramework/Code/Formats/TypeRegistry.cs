// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats;

/// <summary>
/// Engine resource-type ids (as stored in ARC entries) → file extensions used in the raw cache.
/// These are engine type identifiers observed with drinspect, not game content; see docs/formats/arc.md.
/// </summary>
public static class TypeRegistry
{
    static readonly Dictionary<uint, string> Extensions = new()
    {
        [0x3cad8076] = "tex",      // textures (_BM, _NM, ...)
        [0x7470d7e9] = "stex",     // stage textures incl. lightmaps (_LM)
        [0x1041bd9e] = "mod",      // models
        [0x2a51d160] = "enemylay", // enemy layout
        [0x33b68e3e] = "itemlay",  // item layout
        [0x21034c90] = "arcref",   // nested archive reference
        [0x586995b1] = "sreq",     // sound request / bank reference
        [0x11afa688] = "dof",      // depth of field / post settings
        [0x543e41de] = "marker",   // NPC / marker layout
        [0x54503672] = "areahit",  // area trigger volumes
        [0x5e3dc9f3] = "set",      // stage set / layout
        [0x3900dad0] = "sbc",      // collision
        [0x5e4c723c] = "glass",    // glass definitions
        [0x139ee51d] = "lmt",      // motion
        [0x08ef36c1] = "modlay",   // model layout (tool/modellayout): placement of stage pieces
        [0x3c3d0c05] = "hkstage",  // Havok stage data (hkdata/scroll/hk_sNNN): collision
        [0x26c299d0] = "hkveh",    // Havok vehicle data
        [0x1aeb54d1] = "hkvtx",    // Havok vertex data
        [0x482b5b95] = "efl",      // effect list
        [0x32231bd1] = "esd",      // effect set data
        [0x528770df] = "esd2",     // effect set data (event)
        [0x03fae282] = "eff",      // effect (jk)
        [0x3e394a0e] = "npcmov",   // NPC movement
        [0x4126b31b] = "npcmov2",  // NPC movement (second part)
        [0x044bb32e] = "npccell",  // NPC movement cells
        [0x2b93c4ad] = "route",    // route
        [0x0b0b8495] = "scoop",    // scoop list
        [0x0532063f] = "bgmreq",   // BGM stream request (sound/bgm/bgmNNN)
        [0x2e47c723] = "seg",      // sound effect group (sound/se/segNNN)
        [0x75d21272] = "sereq",    // sound effect request
        [0x3d007115] = "sebank",   // object sound effect bank
        [0x5a3ced86] = "sereq2",   // object sound effect request
        [0x4e32817c] = "xfs",      // shader (system/xfshaderdx11)
        [0x264087b8] = "evt",      // event
        [0x5ef1fb52] = "evcam",    // event camera
        [0x4cdf60e9] = "gmd",      // message text
        [0x55a8fb34] = "anm",      // 2D UI animation
        [0x27ce98f6] = "ui",       // UI element
        [0x4f6ffddc] = "emparam",  // enemy model data
        [0x234d7104] = "emparam2", // enemy model data (second part)
        [0x20208a05] = "emparam3", // enemy model data (third part)
        [0x07d3088e] = "omparam",  // object model data
        [0x5a45ba9c] = "maplink",  // map link data (etc/cockpit/maplinkdata)
        [0x124597fe] = "evtsched", // event time schedule
    };

    public static string? ExtensionFor(uint hash) => Extensions.GetValueOrDefault(hash);
}
