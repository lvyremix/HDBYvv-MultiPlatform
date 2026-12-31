"""Regression fixtures for the known old and new smali initializer layouts."""
import re
import unittest

from compat import SCREEN, chat_types, find_sdk_guard, patch_chat_initializer

# Legacy 1.0.6 input layout from the previously working patch anchor.
OLD = '''.method static constructor <clinit>()V
    .locals 3
    .line 1
    const-string v0, "WebcastAudioChatMessage"
    const-string v1, "WebcastFriendChatMessage"
    const-string v2, "WebcastChatMessage"
    filled-new-array {v2, v0, v1}, [Ljava/lang/String;
    move-result-object v0
    invoke-static {v0}, Lb40;->S0([Ljava/lang/Object;)Ljava/util/Set;
    move-result-object v0
    sput-object v0, Lmb2;->a:Ljava/util/Set;
    return-void
.end method'''

# Upstream 1.0.7 constructor, reduced only by removing .line directives.
NEW = '''.method static constructor <clinit>()V
    .locals 6
    const-string v4, "WebcastScreenChatMessage"
    const-string v5, "WebcastPrivilegeScreenChatMessage"
    const-string v0, "WebcastChatMessage"
    const-string v1, "WebcastAudioChatMessage"
    const-string v2, "WebcastFriendChatMessage"
    const-string v3, "WebcastEmojiChatMessage"
    filled-new-array/range {v0 .. v5}, [Ljava/lang/String;
    move-result-object v0
    invoke-static {v0}, Lc60;->O0([Ljava/lang/Object;)Ljava/util/Set;
    move-result-object v0
    sput-object v0, Lqe2;->a:Ljava/util/Set;
    return-void
.end method'''


def sdk_fixture(reg, dns):
    return f''' .method static constructor <clinit>()V
    .locals 13
    sget {reg}, Landroid/os/Build$VERSION;->SDK_INT:I
    const/16 v4, 0x1d
    if-ge {reg}, v4, :cond_1
    :cond_1
    if-lt {reg}, v4, :cond_2
    .line 74
    sget-object {reg}, Lsingleton;->E:Lsingleton;
    new-instance {reg}, L{dns};
    invoke-direct {{{reg}, v3}}, L{dns};-><init>(I)V
    :cond_2
    return-void
.end method'''


class Compatibility(unittest.TestCase):
    def test_old_chat(self):
        result = patch_chat_initializer(OLD, "mb2")
        self.assertEqual(chat_types(result, "mb2"), chat_types(OLD, "mb2") + [SCREEN])
        self.assertEqual(patch_chat_initializer(result, "mb2"), result)

    def test_new_chat_noop_keeps_all_six(self):
        self.assertEqual(patch_chat_initializer(NEW, "qe2"), NEW)
        self.assertEqual(len(chat_types(NEW, "qe2")), 6)

    def test_string_outside_set_not_accepted(self):
        with self.assertRaises(ValueError):
            patch_chat_initializer(NEW.replace("{v0 .. v5}", "{v0 .. v3}"), "qe2")

    def test_wrong_storage_not_accepted(self):
        with self.assertRaises(ValueError):
            patch_chat_initializer(NEW.replace("Lqe2;->a:", "Lother;->a:"), "qe2")

    def test_unrecognized_legacy_layout_is_rejected(self):
        with self.assertRaises(ValueError):
            patch_chat_initializer(NEW.replace(SCREEN, "WebcastAnotherMessage"), "qe2")

    def test_sdk_register_change(self):
        for reg, dns in (("v1", "gb2"), ("v0", "ie2")):
            with self.subTest(reg=reg):
                body = sdk_fixture(reg, dns)
                pattern = find_sdk_guard(body, dns)
                self.assertIsNotNone(pattern)
                patched, count = re.subn(pattern, "nop", body)
                self.assertEqual(count, 1)
                self.assertIn("if-ge", patched)
                self.assertIn(f"new-instance {reg}, L{dns};", patched)

    def test_sdk_wrong_class_or_threshold(self):
        self.assertIsNone(find_sdk_guard(sdk_fixture("v0", "ie2"), "gb2"))
        with self.assertRaises(ValueError):
            find_sdk_guard(sdk_fixture("v0", "ie2").replace("0x1d", "0x1e"), "ie2")

    def test_sdk_ambiguity_fails_closed(self):
        body = sdk_fixture("v0", "ie2")
        with self.assertRaises(ValueError):
            find_sdk_guard(body + body, "ie2")


if __name__ == "__main__":
    unittest.main()
