# SPDX-License-Identifier: MIT
"""Exercise the public documentation with Python 3.9+ and the .NET 8 SDK."""
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from xml.sax.saxutils import quoteattr

ROOT = Path(__file__).resolve().parents[2]
CORE = ROOT / 'tests/core/Core.csproj'


def snippets(name, language):
    page = (ROOT / 'docs' / name).read_text(encoding='utf-8')
    return re.findall(r'^```' + language + r'\n(.*?)\n```$', page, re.M | re.S)


def generate(directory):
    subprocess.run([sys.executable, str(ROOT / 'tools/new_plugin.py'), 'com.example.beads',
                    'beadpts', str(directory)], check=True)
    package = directory / 'com.example.beads'
    deps = json.loads((package / 'package.json').read_text(encoding='utf-8'))['dependencies']
    readme = (package / 'README.md').read_text(encoding='utf-8')
    if deps['co.moholo.universalgaussiansplatting'] not in readme or 'BEADPTS 512' not in readme:
        raise ValueError('Starter instructions do not match the generated package')

    method, = snippets('FORMAT-TUTORIAL.md', 'csharp')
    sample, = snippets('FORMAT-TUTORIAL.md', 'text')
    data = package / 'Runtime/DotsPlugin.cs'
    src = data.read_text(encoding='utf-8').replace('"BEADPTS "', '"BEADPTS 1"')
    start = src.index('        public IGaussianSource Load(')
    end = src.index('\n    }', start)
    body = '\n'.join('        ' + line if line else '' for line in method.splitlines())
    data.write_text(src[:start] + body + src[end:], encoding='utf-8')
    (directory / 'heart.beadpts').write_text(sample + '\n', encoding='ascii')

    # Extract the two standalone helpers. The MonoBehaviour needs Unity.
    helpers = snippets('RUNTIME.md', 'csharp') + snippets('PLUGINS.md', 'csharp')
    for name in ('TwoPoses', 'CaptureInfo'):
        code, = [s for s in helpers if 'public static class ' + name in s]
        (directory / (name + '.cs')).write_text(code + '\n', encoding='utf-8')
    patterned, listed = snippets('SOURCES.md', 'json')
    for name, contents in [('pattern', patterned), ('list', listed)]:
        json.loads(contents)
        (directory / (name + '.json')).write_text(contents, encoding='utf-8')


def check(directory):
    generate(directory)
    (directory / 'Tutorial.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include={quoteattr(CORE.as_posix())}/>
    <Compile Include="com.example.beads/Runtime/*.cs;CaptureInfo.cs;TwoPoses.cs;Check.cs"/>
  </ItemGroup>
</Project>""", encoding='utf-8')
    (directory / 'Check.cs').write_bytes((ROOT / 'tests/docs/Check.cs').read_bytes())
    subprocess.run(['dotnet', 'run', '--project', 'Tutorial.csproj', '-c', 'Release'],
                   cwd=directory, check=True)


if __name__ == '__main__':
    with tempfile.TemporaryDirectory() as tmp:
        check(Path(tmp))
