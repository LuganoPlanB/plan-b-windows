These synthetic files were generated on native Windows AMD64 using the actual
v0.1.0 production assemblies at b28a218709da28333153d73c2a01e0a216faf66f,
on 2026-12-24T21:21:56Z. They contain no real account data. The released settings
serializer retains retired property names deliberately; options.json is an
explicit operator selection used only by the migration regression.

Former product names in settings.json and options.json are historical serialized
input and explicit operator selections, not current owned identifiers or runtime
aliases. Preserve the generated input bytes for regression/provenance checks.
The production importer has no embedded former-name field map. The profile guide
shows those source names only where the operator chooses a one-time migration.

| File | SHA256 |
| --- | --- |
| settings.json | 92B64781CEFD35452CDDF7AF96CDB6E4ED0F623BC0CD4D489259C5431FC56C44 |
| programs.xml | 5990B02E7224D91EBA3BBE65045BA4E4C8628D9B9D7C928E641E66C1250C25CF |
| stacks.xml | 65FF517327C109B01553031BA379034D840071F0B01FC3A9BF6E1C53D76235ED |

The Settings object was serialized with the released SettingsFile JSON options.
Programs and Stacks used the released CategoryList.Serialize and
StacksPersistence.Save methods. Released Common assembly SHA256:
56513B08DF53675E465734FF4EBA8F2EFE6B2E69592684F737B764BA05FE49C0.
Released AppGrabber assembly SHA256:
F17D7E610CFE08CA4375CC25A02DFC787D602BDEA8E13CC7CEEC22D2B1A061E4.
