
using LumeraBackend.Models;
using LumeraBackend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LumeraBackend.Controllers;

[ApiController]
[Route("api/products")]
public class ProductsController : ControllerBase
{
    private readonly StoreData storeData;
    private readonly string uploadsFolder;

    public ProductsController(IWebHostEnvironment environment, StoreData storeData)
    {
        this.storeData = storeData;

        uploadsFolder = Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "uploads");

        Directory.CreateDirectory(uploadsFolder);
    }

    [HttpGet]
    public async Task<IActionResult> GetProducts()
    {
        return Ok(await storeData.ReadProductsAsync());
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetProduct(int id)
    {
        var product = (await storeData.ReadProductsAsync()).FirstOrDefault(p => p.Id == id);

        if (product == null)
            return NotFound(new { message = "Product not found." });

        return Ok(product);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("upload")]
    public async Task<IActionResult> UploadImage(IFormFile image)
    {
        if (image == null || image.Length == 0)
            return BadRequest(new { message = "Please select an image." });

        if (image.Length > 5 * 1024 * 1024)
            return BadRequest(new { message = "Image must be smaller than 5 MB." });

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
        var extension = Path.GetExtension(image.FileName).ToLowerInvariant();

        if (!allowedExtensions.Contains(extension))
            return BadRequest(new { message = "Only JPG, JPEG, PNG, WEBP and GIF images are allowed." });

        var fileName = $"{Guid.NewGuid()}{extension}";
        var imagePath = Path.Combine(uploadsFolder, fileName);

        await using (var stream = new FileStream(imagePath, FileMode.Create))
        {
            await image.CopyToAsync(stream);
        }

        var imageUrl = $"{Request.Scheme}://{Request.Host}/uploads/{fileName}";

        return Ok(new { imageUrl });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<IActionResult> AddProduct(Product product)
    {
        string? error = Validate(product);

        if (error != null)
            return BadRequest(new { message = error });

        return await storeData.WriteAsync<IActionResult>(async () =>
        {
            var products = await storeData.ReadProductsAsync();

            product.Id = products.Count == 0
                ? 1
                : products.Max(p => p.Id) + 1;

            product.Name = product.Name.Trim();
            product.Category = product.Category.Trim();

            products.Add(product);
            await storeData.SaveProductsAsync(products);

            return Ok(product);
        });
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdateProduct(int id, Product updatedProduct)
    {
        string? error = Validate(updatedProduct);

        if (error != null)
            return BadRequest(new { message = error });

        return await storeData.WriteAsync<IActionResult>(async () =>
        {
            var products = await storeData.ReadProductsAsync();
            var product = products.FirstOrDefault(p => p.Id == id);

            if (product == null)
                return NotFound(new { message = "Product not found." });

            product.Name = updatedProduct.Name.Trim();
            product.Price = updatedProduct.Price;
            product.Category = updatedProduct.Category.Trim();
            product.Image = updatedProduct.Image;
            product.Stock = updatedProduct.Stock;

            await storeData.SaveProductsAsync(products);

            return Ok(product);
        });
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeleteProduct(int id)
    {
        return await storeData.WriteAsync<IActionResult>(async () =>
        {
            var products = await storeData.ReadProductsAsync();
            var product = products.FirstOrDefault(p => p.Id == id);

            if (product == null)
                return NotFound(new { message = "Product not found." });

            products.Remove(product);
            await storeData.SaveProductsAsync(products);

            return Ok(new { message = "Product deleted successfully." });
        });
    }

    private static string? Validate(Product product)
    {
        if (string.IsNullOrWhiteSpace(product.Name) ||
            string.IsNullOrWhiteSpace(product.Category) ||
            product.Price < 0)
            return "Invalid product data.";

        if (product.Stock.HasValue && (product.Stock.Value < 0 || product.Stock.Value > 1_000_000))
            return "Stock must be a whole number of 0 or more.";

        return null;
    }
}
