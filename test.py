import json
import os
import secrets
from urllib.request import Request, urlopen
from urllib.error import HTTPError

base = "http://127.0.0.1:5100/api"
key = os.environ["CATALOG_KEY"]
token = ""
checks = 0


def call(method, path, status=200, data=None, admin=False):
    global checks
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if admin:
        headers["X-Catalog-Key"] = key
    body = json.dumps(data).encode() if data is not None else None
    try:
        result = urlopen(Request(base + path, body, headers, method=method), timeout=15)
    except HTTPError as error:
        result = error
    with result:
        raw = result.read()
        if result.status != status:
            raise RuntimeError((method, path, result.status, status, raw[:200]))
        checks += 1
        if status < 300 and raw:
            return json.loads(raw)


def register():
    credentials = dict(email=secrets.token_hex(8) + "@example.org", password=secrets.token_hex(12))
    call("POST", "/users/register", 201, credentials)
    call("POST", "/users/register", 409, credentials)
    call("POST", "/users/login", 401, dict(credentials, password="incorrect"))
    return call("POST", "/users/login", 200, credentials)["token"]


call("GET", "/cart", 401)
token = register()
me = call("GET", "/users/me")
assert "passwordHash" not in me
item = dict(name="Mochi-" + secrets.token_hex(4), price=150)
call("POST", "/products", 403, item)
pid = call("POST", "/products", 201, item, True)["id"]
product = f"/products/{pid}"
cart = f"/cart/{pid}"
assert len(call("GET", "/products?q=" + item["name"].lower())) == 1
call("PUT", cart, 400, {"quantity": 0})
call("PUT", cart, 204, {"quantity": 2})
assert call("GET", "/cart")[0]["quantity"] == 2
call("PUT", product, 200, dict(item, price=180), True)
call("POST", "/orders", 422)
call("PUT", "/users/me", 400, dict(name="", address=""))
profile = dict(name="Олег", address="Лесная, 1")
call("PUT", "/users/me", 200, profile)
order = call("POST", "/orders", 201)
assert order["total"] == 360 and order["userId"] == me["id"]
assert call("GET", "/cart") == []
call("POST", "/orders", 400)
path = "/orders/" + order["id"]
call("PUT", "/users/me", 200, dict(profile, address="Мира, 2"))
assert call("GET", "/users/me")["address"] == "Мира, 2"
assert call("GET", path)["address"] == profile["address"]
call("PUT", cart, 204, {"quantity": 1})
call("DELETE", product, 204, admin=True)
call("POST", "/orders", 409)
assert len(call("GET", "/cart")) == 1
call("DELETE", cart, 204)
assert call("GET", path)["total"] == 360
token = register()
assert call("GET", "/orders") == []
call("GET", path, 404)
call("POST", "/users/logout", 204)
call("GET", "/orders", 401)
print(f"OK ({checks} HTTP requests)")
