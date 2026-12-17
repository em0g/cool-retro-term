// The square that every pass draws. qt_TexCoord0 is (0,0) at the top left of the picture,
// as in Qt's ShaderEffect. Passes into textures keep the picture's top in the texture's
// first row; the last pass, onto the window, turns it right side up.
layout(location = 0) in vec2 aPos;
uniform float flipY;
out vec2 qt_TexCoord0;

void main() {
    qt_TexCoord0 = aPos;
    vec2 p = aPos * 2.0 - 1.0;
    p.y *= flipY;
    gl_Position = vec4(p, 0.0, 1.0);
}
