"""Create a new Loader-794 folder next to this file. Requires Python 3.9+."""
from hashlib import sha256
from io import BytesIO
from pathlib import Path
from urllib.request import Request, urlopen
from zipfile import ZipFile


def fetch(url, digest):
    print("Downloading", url.rsplit("/", 1)[-1])
    request = Request(url, headers={"User-Agent": "OPERATOR-Mod-Setup/1.0 (Windows x64)"})
    with urlopen(request, timeout=120) as response:
        data = response.read()
    if sha256(data).hexdigest() != digest:
        raise ValueError(f"SHA-256 mismatch for {url}")
    return data


def stage(folder):
    if folder.exists():
        raise FileExistsError(f"Output already exists: {folder}")
    loader = fetch(
        "https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip",
        "0db23e255f957d8c8e1eb5fa4c3a02487b14b9440eb2864abf30e9ec76ca1f60")
    unity = fetch("https://unity.bepinex.dev/libraries/6000.7.1.zip",
                  "af30b82e5780ce42b455b60aedbbbfbda06d469b03e2f2358d7d82e4378a46e5")
    version = "2022.1.0-development.1788"
    replacements = {}
    for package, entry, digest in (
        ("samboy063.cpp2il.core", "lib/netstandard2.0/Cpp2IL.Core.dll",
         "aa656fb72d73eb761e85662a853ee5e2ea84f6a1cb4913c3c62c166346e09761"),
        ("samboy063.libcpp2il", "lib/net6.0/LibCpp2IL.dll",
         "cf7c71a84a0219b1342261bac4dd10ec3266db6c9a2c9ab2890f96e29c2dd385"),
    ):
        url = f"https://nuget.samboy.dev/v3/package/{package}/{version}/{package}.{version}.nupkg"
        with ZipFile(BytesIO(fetch(url, digest))) as archive:
            replacements["BepInEx/core/" + Path(entry).name] = archive.read(entry)

    # Only build a new directory. Never replace a loader in a game installation.
    folder.mkdir()
    with ZipFile(BytesIO(loader)) as archive:
        for item in archive.infolist():
            if item.filename not in replacements:
                archive.extract(item, folder)
    for name, data in replacements.items():
        (folder / name).write_bytes(data)
    libs = folder / "BepInEx/unity-libs"
    libs.mkdir(exist_ok=True)
    (libs / "6000.7.1.zip").write_bytes(unity)
    print("Prepared loader files in", folder)


if __name__ == "__main__":
    stage(Path(__file__).resolve().parent / "Loader-794")
