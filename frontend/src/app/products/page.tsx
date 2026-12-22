import { Suspense } from "react";
import {
  getServerCategoriesTree,
  getServerProductFacets,
  getServerProducts
} from "@/lib/server-api";
import { ProductCatalogClient } from "@/components/ProductCatalogClient";

export default async function ProductsPage({
  searchParams
}: {
  searchParams: Promise<Record<string, string | string[] | undefined>>;
}) {
  const sp = await searchParams;
  const query = new URLSearchParams();
  Object.entries(sp).forEach(([k, v]) => {
    if (typeof v === "string" && v) query.set(k, v);
  });
  if (!query.has("pageNumber")) query.set("pageNumber", "1");
  if (!query.has("pageSize")) query.set("pageSize", "12");
  if (!query.has("sort")) query.set("sort", "newest");

  const [products, categories, facets] = await Promise.all([
    getServerProducts(query.toString()),
    getServerCategoriesTree(),
    getServerProductFacets(query.toString())
  ]);

  return (
    <Suspense>
      <ProductCatalogClient
        initialProducts={products}
        categories={categories}
        facets={facets}
      />
    </Suspense>
  );
}
