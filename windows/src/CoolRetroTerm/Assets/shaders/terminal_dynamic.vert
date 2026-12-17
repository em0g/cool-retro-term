// Ported from cool-retro-term app/shaders/terminal_dynamic.vert
// Copyright (c) 2013-2026 Filippo Scognamiglio, GPL-3.0-or-later.
// Changes for the Windows port: GLSL 3.30, plain uniforms instead of Qt's uniform block.
layout(location = 0) in vec2 aPos;

uniform float flipY;
uniform float time;
uniform float horizontalSync;
uniform float horizontalSyncStrength;
uniform float flickering;
uniform sampler2D noiseSource;

out vec2 qt_TexCoord0;
out float vBrightness;
out float vDistortionScale;
out float vDistortionFreq;

void main() {
    qt_TexCoord0 = aPos;

    vec2 coords = vec2(fract(time / 2.048), fract(time / 1048.576));
    vec4 initialNoiseTexel = texture(noiseSource, coords);

    vBrightness = 1.0 + (initialNoiseTexel.g - 0.5) * flickering;

    float randval = horizontalSyncStrength - initialNoiseTexel.r;
    vDistortionScale = step(0.0, randval) * randval * horizontalSyncStrength * horizontalSync;
    vDistortionFreq = mix(4.0, 40.0, initialNoiseTexel.g) * step(0.0, horizontalSync);

    vec2 p = aPos * 2.0 - 1.0;
    p.y *= flipY;
    gl_Position = vec4(p, 0.0, 1.0);
}
