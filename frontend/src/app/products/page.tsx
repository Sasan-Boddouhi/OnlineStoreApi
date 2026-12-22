import { Suspense } from "react";
import { getServerCategoriesTree, getServerProducts } from "@/lib/server-api";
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
  if (!query.has("pageSize")) query.set("pageSize", "12");

  const [products, categories] = await Promise.all([
    getServerProducts(query.toString()),
    getServerCategoriesTree()
  ]);

  return (
    <Suspense>
      <ProductCatalogClient initialProducts={products} categories={categories} />
    </Suspense>
  );
}
