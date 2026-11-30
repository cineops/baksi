# Third-Party Open-Source Notices (Üçüncü Parti Açık Kaynak Bildirimleri)

**CINEOPS · BAKSI** (`github.com/cineops/baksi`) açık kaynaklı bir masaüstü uygulamasıdır (MIT Lisansı).
Bu yazılım dışarıdan imzasız ikili (`.exe`) araçlar barındırmaz; tüm analiz motorları yerel C# koduyla çalışır ve aşağıda listelenen açık kaynaklı bileşenlerden yararlanır:

---

## 1. .NET Runtime & Libraries (`System.Security.Cryptography.Xml`, `Windows Forms`)
- **Telif Hakkı:** Copyright (c) .NET Foundation and Contributors
- **Lisans:** MIT License
- **Kaynak:** https://github.com/dotnet/runtime

```text
The MIT License (MIT)
Copyright (c) .NET Foundation and Contributors
All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.
```

---

## 2. Microsoft Edge WebView2 SDK (`Microsoft.Web.WebView2`)
- **Telif Hakkı:** Copyright (c) Microsoft Corporation. All rights reserved.
- **Lisans:** BSD-Style License (Redistribution and use in source and binary forms permitted)
- **Kaynak:** https://aka.ms/webview2

```text
Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:
* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.
* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.
* The name of Microsoft Corporation, or the names of its contributors may not
  be used to endorse or promote products derived from this software without
  specific prior written permission.
```

---

## 3. Inter Typeface Family
- **Telif Hakkı:** Copyright (c) 2016-2024 The Inter Project Authors (Rasmus Andersson)
- **Lisans:** SIL Open Font License, Version 1.1 (OFL-1.1)
- **Kaynak:** https://github.com/rsms/inter

---

## 4. SMPTE / Interop Digital Cinema Specifications & ClairMeta Acknowledgement
- **Standart Referansları:** SMPTE ST 429-2, ST 429-7 (CPL), ST 429-8 (PKL), ST 429-9 (ASSETMAP/VOLINDEX), ST 430-1 / ST 430-2 (KDM & Digital Certificate), ST 377-1 (MXF) ve ISDCF Digital Cinema Naming Convention.
- **Mimari Teşekkür:** Ayrıntılı DCP denetim kural kodları ve kontrol kapsamı tasarlanırken açık kaynaklı **ClairMeta** (`github.com/Ymagis/ClairMeta` — Copyright (c) Ymagis, BSD 3-Clause License) projesinin denetim metodolojisinden ilham alınmıştır. BAKSI içerisinde ClairMeta kaynak kodu veya Python çalışma zamanı gömülü değildir; tüm denetimler bağımsız yerel C# motoruyla yürütülür.
