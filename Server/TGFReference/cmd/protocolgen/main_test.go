package main

import "testing"

func TestValidRoute(t *testing.T) {
	cases := map[string]bool{
		"session.Handshake": true,
		"game.Echo":         true,
		"missing":           false,
		"a.b.c":             false,
		".Method":           false,
		"module.":           false,
	}
	for route, want := range cases {
		if actual := validRoute(route); actual != want {
			t.Errorf("路由 %q 校验结果=%v，期望=%v", route, actual, want)
		}
	}
}

func TestReserveIDRejectsDuplicates(t *testing.T) {
	ids := make(map[uint32]string)
	if err := reserveID(ids, 1001, "first"); err != nil {
		t.Fatalf("首次分配失败：%v", err)
	}
	if err := reserveID(ids, 1001, "second"); err == nil {
		t.Fatal("重复消息号没有被拒绝")
	}
}
