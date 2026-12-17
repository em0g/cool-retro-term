// Ported from cool-retro-term app/shaders/burn_in.frag
// Copyright (c) 2013-2026 Filippo Scognamiglio, GPL-3.0-or-later.
// Changes for the Windows port: GLSL 3.30, plain uniforms instead of Qt's uniform block.
in vec2 qt_TexCoord0;
out vec4 fragColor;

uniform float qt_Opacity;
uniform float burnInLastUpdate;
uniform float burnInTime;
uniform float prevLastUpdate;

uniform sampler2D txt_source;
uniform sampler2D burnInSource;

float rgb2grey(vec3 v) {
    return dot(v, vec3(0.21, 0.72, 0.04));
}

void main() {
    vec2 coords = qt_TexCoord0;

    vec3 txtColor = texture(txt_source, coords).rgb;
    vec4 accColor = texture(burnInSource, coords);

    float prevMask = accColor.a;

    float blurDecay = clamp((burnInLastUpdate - prevLastUpdate) * burnInTime, 0.0, 1.0);
    blurDecay = max(0.0, blurDecay - prevMask);
    vec3 color = max(accColor.rgb - vec3(blurDecay), txtColor);

    float currMask = step(rgb2grey(color), rgb2grey(txtColor));

    fragColor = vec4(color, currMask) * qt_Opacity;
}
