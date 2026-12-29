# VISE Menu for .NET

This offline single-player mod ports [VISE Menu](https://github.com/letilav0/VISE/tree/2b9fe256/plugins/vise-menu) by letilav0 from commit 2b9fe256, updated to v1.2.0. The menu design follows upstream's GTAVMenuBase-style overlay. The original C++ README credits [shyncf-source/gta6-runtime-hashes](https://github.com/shyncf-source/gta6-runtime-hashes) for world POI coordinates and hashes. The scenario catalog also uses that project's data. Vehicle and preview research includes Kerosene and afkarxyz. The original preview notices follow for the catalogs and their sources. This port includes no game images or game binaries. Picture previews are read from the installed game at run time.

The managed entity array layout follows the ACDevkit/Kerosene work credited in upstream scarlett_runtime.cpp. The asynchronous task design there credits ACDevkit/Kerosene and ACDevkit/ViceHook (MIT). That pinning and the game-function calls are built into `vise-menu-native.dll`.

## vise-menu-native.dll

`vise-menu-native.dll` (source: `native/menu_helper`) compiles upstream VISE Menu sources unchanged behind a C API: `scarlett_runtime`, `vehicle_handling`, `fast_run_hooks`, `first_person_controller`, `scarlett_image`, their headers and catalog data, and the VISE SDK headers, under the MIT License below (Copyright (c) 2026 letilav0). The Fast Run hooks are credited upstream to QuicksilverVI (ApolloVulpez), MIT. Other credits are kept in the source files, including ACDevkit/Kerosene, ACDevkit/ViceHook and joeplenty/menyoo-dx12.

```
MIT License

Copyright (c) 2026 letilav0
Copyright (c) 2026 VISE.NET contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

```

# Picture reader

`Previews/TextureStore.cs`, `BcPack.cs`, `Bc7.cs` and `Data/BcPackTables.json` are a C# port of upstream
`src/ttpf.cpp` and `src/ttpf.h`, which come from [Kerosene](https://github.com/ACDevkit/Kerosene/tree/v0.13.0-alpha/src).
The extended catalogs use ACDevkit/Kerosene 61d9170 data/objects.txt, data/peds.txt,
data/vehicles.txt, data/vehicle_parts.txt, data/weapons.txt and vehicle body part lists from src/vehpresets.cpp.
The native preview mappings use Kerosene's vehicle picture research and the game catalog.
The reader includes a port of [bcpack-rs](https://github.com/Ahmet-Dedeler/bcpack-rs) by Ahmet Dedeler
(used under MIT), rANS tables from Microsoft's silicon-rans and Austin Appleby's public-domain MurmurHash3.

```
MIT License

Copyright (c) 2026 ACDevkit and the Kerosene contributors (https://github.com/ACDevkit/Kerosene, https://kerosene.gg)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
MIT License

Copyright (c) 2026 Ahmet Dedeler

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

```
MIT License

  Copyright (c) Microsoft Corporation.

  Permission is hereby granted, free of charge, to any person obtaining a copy
  of this software and associated documentation files (the "Software"), to deal
  in the Software without restriction, including without limitation the rights
  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
  copies of the Software, and to permit persons to whom the Software is
  furnished to do so, subject to the following conditions:

  The above copyright notice and this permission notice shall be included in all
  copies or substantial portions of the Software.

  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
  SOFTWARE
```

# Story missions and translations

`Data/StoryMissions.json` comes from upstream `sdk/include/vise_story.hpp`, whose mission list is from
[ViceHook v0.9.1](https://github.com/ACDevkit/ViceHook) `menu/storylist.h`, used under the MIT License.
`Data/Locale_*.json` are the de, es, fr, pt-BR, ru and tr packs of upstream `plugins/vise-menu/locales`
(MIT, Copyright (c) 2026 letilav0 and contributors).

```
ViceHook v0.9.1 story catalog and story VM research
https://github.com/0x000NULL/vicehook/tree/v0.9.1

MIT License

Copyright (c) 2026 Ethan Aldrich

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
